using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Protection;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Features.Companies.SetSoftware;

/// <summary>
/// Crea o actualiza el software de cada familia que trae la solicitud, en el ambiente actual de esa familia. El PIN
/// se cifra con <see cref="ISecretProtector"/> y el propósito del PIN de software; en la base solo queda
/// <c>pin_cipher</c>. Sin URL en la solicitud, un software nuevo toma la del servicio de la DIAN de su ambiente y uno
/// existente conserva la suya (el PHP la volvía a habilitación aunque la empresa estuviera en producción).
/// </summary>
/// <remarks>
/// Auditoría (fase 7b, S3.4): un solo <c>company.software_updated</c> con, por cada familia que cambió, su ambiente y los
/// campos nuevos; del PIN solo queda <c>pin_changed: true</c> cuando llegó uno, nunca el valor ni el cifrado, y del
/// identificador del software y del id del set de pruebas solo <c>software_id_changed</c> y <c>test_set_id_changed</c>
/// cuando cambiaron. Si nada cambió, no queda registro. El parámetro <paramref name="audit"/> es opcional solo para las pruebas que arman el caso de
/// uso a mano.
/// </remarks>
internal sealed class SetSoftwareHandler(
    ICompanyRepository companies, ITenantContext tenant, ISecretProtector secrets, IDianServiceUrls dianUrls, IAuditTrail? audit = null)
    : IHandler<SetSoftwareCommand, SoftwareSavedResponse>
{
    public async Task<Result<SoftwareSavedResponse>> HandleAsync(SetSoftwareCommand request, CancellationToken ct)
    {
        var own = await CompanyAccess.OwnCompanyAsync(companies, tenant, request.Nit, ct);
        if (!own.IsSuccess)
        {
            return own.Error;
        }

        var companyId = own.Value.Id;
        var environments = await companies.GetEnvironmentsAsync(companyId, ct);
        var software = (await companies.GetSoftwareAsync(companyId, ct)).ToList();
        var entries = request.Entries();

        // Un software nuevo necesita su identificador (el PIN ya lo exige el validador junto con él).
        var missing = entries
            .Where(entry => entry.Identifier is null && Find(software, entry, environments) is null)
            .Select(entry => new FieldError(entry.IdField, PhpMessages.Required(entry.IdField)))
            .ToList();
        if (missing.Count > 0)
        {
            return Error.Validation(missing);
        }

        var saved = new List<CompanySoftware>();
        var audited = new JsonArray();
        foreach (var entry in entries)
        {
            var typeEnvironmentId = Environments.CurrentFor(environments, entry.Kind);
            var row = Find(software, entry, environments);
            var before = row is null ? new Dictionary<string, object?>() : CompanyAudit.SoftwareData(row);
            if (row is null)
            {
                row = new CompanySoftware
                {
                    CompanyId = companyId,
                    DocumentKind = entry.Kind,
                    TypeEnvironmentId = typeEnvironmentId,
                    SoftwareIdentifier = entry.Identifier!,
                    PinCipher = secrets.Protect(SecretPurposes.SoftwarePin, entry.Pin!),
                    DianUrl = entry.Url ?? dianUrls.ForEnvironment(typeEnvironmentId),
                    TestSetId = entry.TestSetId,
                };
                companies.Add(row);
            }
            else
            {
                row.SoftwareIdentifier = entry.Identifier ?? row.SoftwareIdentifier;
                row.PinCipher = entry.Pin is null ? row.PinCipher : secrets.Protect(SecretPurposes.SoftwarePin, entry.Pin);
                row.DianUrl = entry.Url ?? row.DianUrl;
                row.TestSetId = entry.TestSetId ?? row.TestSetId;
            }

            saved.Add(row);
            if (AuditedChange(row, before, pinChanged: entry.Pin is not null) is { } change)
            {
                audited.Add(change);
            }
        }

        if (audited.Count > 0)
        {
            audit?.Record(new AuditEntry(
                AuditActions.CompanySoftwareUpdated, AuditEntityTypes.Software, companyId.ToString(), companyId, new JsonObject { ["software"] = audited }));
        }

        return new SoftwareSavedResponse { Software = saved.Select(CompanyMapper.Map<SoftwareResponse>).ToList() };
    }

    /// <summary>Lo que cambió en el software de una familia, con su familia y ambiente; nulo si no cambió nada.</summary>
    private static JsonObject? AuditedChange(CompanySoftware row, Dictionary<string, object?> before, bool pinChanged)
    {
        var fields = AuditChanges.Diff(before, CompanyAudit.SoftwareData(row));
        if (fields is null && !pinChanged)
        {
            return null;
        }

        var change = new JsonObject
        {
            ["document_kind"] = CompanyAudit.Kind(row.DocumentKind),
            ["type_environment_id"] = row.TypeEnvironmentId,
        };
        if (pinChanged)
        {
            change["pin_changed"] = true;
        }

        foreach (var (field, value) in fields ?? new JsonObject())
        {
            var (name, logged) = CompanyAudit.Flagged(field, value);
            change[name] = logged;
        }

        return change;
    }

    private static CompanySoftware? Find(List<CompanySoftware> software, SoftwareEntry entry, IReadOnlyList<CompanyEnvironment> environments)
    {
        var typeEnvironmentId = Environments.CurrentFor(environments, entry.Kind);
        return software.FirstOrDefault(row => row.DocumentKind == entry.Kind && row.TypeEnvironmentId == typeEnvironmentId);
    }
}
