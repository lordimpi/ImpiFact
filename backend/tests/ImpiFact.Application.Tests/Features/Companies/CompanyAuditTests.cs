using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Features.Companies.SetEnvironment;
using ImpiFact.Application.Features.Companies.UpsertResolution;
using ImpiFact.Application.Tests.Auditing;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Tests.Features.Companies;

/// <summary>
/// What the company use cases give to the audit trail (phase 7b, T3b, S3.4) in the cases the integration tests do not
/// reach: the resolutions left inactive by <c>delete_all_type_resolutions</c> and a switch of several families at once.
/// </summary>
public sealed class CompanyAuditTests
{
    private FakeCompanyRepository _companies = null!;
    private Company _own = null!;
    private FakeAuditTrail _audit = null!;

    [SetUp]
    public void SetUp()
    {
        _companies = new FakeCompanyRepository();
        _own = CompanySamples.Company();
        _companies.Stored.Add(_own);
        _companies.Stored.Add(new CompanyEnvironment { CompanyId = _own.Id, DocumentKind = DocumentKind.Invoice, TypeEnvironmentId = 2 });
        _companies.Stored.Add(new CompanyEnvironment { CompanyId = _own.Id, DocumentKind = DocumentKind.Payroll, TypeEnvironmentId = 2 });
        _audit = new FakeAuditTrail();
    }

    [Test]
    public async Task A_new_resolution_that_replaces_the_others_lists_the_ones_it_left_inactive_and_never_the_technical_key()
    {
        var active = new Resolution { Id = Guid.CreateVersion7(), CompanyId = _own.Id, DocumentTypeId = 1, TypeEnvironmentId = 2, Prefix = "OLD", IsActive = true };
        var inactive = new Resolution { Id = Guid.CreateVersion7(), CompanyId = _own.Id, DocumentTypeId = 1, TypeEnvironmentId = 2, Prefix = "OFF", IsActive = false };
        _companies.Stored.Add(active);
        _companies.Stored.Add(inactive);

        var result = await new UpsertResolutionHandler(_companies, new FakeNumberingSequences(), CompanySamples.CompanyKey(_own.Id), _audit)
            .HandleAsync(new UpsertResolutionCommand
            {
                TypeDocumentId = 1, Prefix = "NEW", Resolution = "1876", ResolutionDate = "2019-01-19", TechnicalKey = "clave-tecnica-secreta",
                From = 1, To = 100, DateFrom = "2019-01-19", DateTo = "2030-01-19", DeleteAllTypeResolutions = true,
            }, CancellationToken.None);

        Assert.That(result.IsSuccess, Is.True);
        var entry = _audit.Recorded.Single();
        Assert.Multiple(() =>
        {
            Assert.That(entry.Action, Is.EqualTo(AuditActions.CompanyResolutionCreated));
            Assert.That(entry.EntityId, Is.EqualTo(result.Value.Resolution.Id.ToString()));
            Assert.That(entry.Changes!["deactivated_resolution_ids"]!.ToJsonString(), Is.EqualTo($"""["{active.Id}"]"""), "Only the one that was active.");
            Assert.That(entry.Changes["technical_key_changed"]!.GetValue<bool>(), Is.True);
            Assert.That(entry.Changes.ToJsonString(), Does.Not.Contain("clave-tecnica-secreta"));
        });
    }

    [Test]
    public async Task Switching_several_families_records_one_production_switch_with_only_the_families_that_changed()
    {
        _companies.Stored.Add(new CompanySoftware
        {
            CompanyId = _own.Id, DocumentKind = DocumentKind.Invoice, TypeEnvironmentId = 2, SoftwareIdentifier = "s", PinCipher = "c", DianUrl = "u",
        });

        var result = await new SetEnvironmentHandler(_companies, CompanySamples.CompanyKey(_own.Id), new FakeDianUrls(), _audit)
            .HandleAsync(new SetEnvironmentCommand { FacturaVentas = 1, Nomina = 2, DocumentosSoporte = 2 }, CancellationToken.None);

        Assert.That(result.IsSuccess, Is.True);
        var entry = _audit.Recorded.Single();
        Assert.Multiple(() =>
        {
            Assert.That(entry.Action, Is.EqualTo(AuditActions.CompanyProductionSwitched));
            Assert.That((entry.EntityType, entry.EntityId, entry.CompanyId), Is.EqualTo((AuditEntityTypes.Environment, _own.Id.ToString(), (Guid?)_own.Id)));
            Assert.That(JsonNode.DeepEquals(entry.Changes, JsonNode.Parse("""{"type_environment_ids":{"invoice":1,"support_document":2}}""")),
                Is.True, entry.Changes!.ToJsonString());
        });
    }
}
