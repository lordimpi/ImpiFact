using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions;
using ImpiFact.Domain.Billing;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Documents;
using ImpiFact.Integration.Tests.Companies;
using Microsoft.EntityFrameworkCore;

// Same namespace as the issue tests so that DocumentIssueHost (a namespace-scoped SetUpFixture) starts the API for it.
namespace ImpiFact.Integration.Tests.DocumentIssue;

/// <summary>
/// Packages by family through the real API and PostgreSQL (phase 7b, S2 and S2.1): a family is in the plan when the plan has
/// its quota row; a family outside the package answers 403 <c>plan.family_not_included</c> with its own message, distinct
/// from <c>plan.limit_reached</c>. The health-sector invoice needs its own package; the standard invoice does not.
/// </summary>
[Category("Integration")]
public sealed class PlanPackageIssueApiTests
{
    private const string SupportRoute = "/api/v1/documents/support-documents";

    private const string HealthNotIncluded =
        "El plan de la empresa no incluye la factura del sector salud. Solicite a su proveedor de ImpiFact que agregue ese paquete al plan.";

    private static int planSequence = 3100;

    private static CompanyApiFactory Api => DocumentIssueHost.Api;

    private static readonly object[] SupportResolutions =
    [
        .. IssuerSetup.GoldenResolutions,
        new Dictionary<string, object>
        {
            ["type_document_id"] = 11, ["prefix"] = "SEDS", ["resolution"] = "18760000001", ["resolution_date"] = "2022-01-01",
            ["from"] = 984000000, ["to"] = 985000000, ["date_from"] = "2022-01-01", ["date_to"] = "2030-01-19",
        },
    ];

    [Test]
    public async Task A_health_invoice_with_a_plan_without_the_health_package_answers_403_family_not_included()
    {
        using var issuer = await NewIssuerAsync();
        await AssignPlanAsync(issuer, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100 });

        using var response = await PostAsync(issuer.Client, "/api/v1/documents/invoices", HealthInvoice());

        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), text);
        using var json = JsonDocument.Parse(text);
        Assert.Multiple(async () =>
        {
            Assert.That(json.RootElement.GetProperty("code").GetString(), Is.EqualTo("plan.family_not_included"));
            Assert.That(json.RootElement.GetProperty("message").GetString(), Is.EqualTo(HealthNotIncluded));
            Assert.That(await CountDocumentsAsync(issuer), Is.Zero, "Nothing is stored and no number is taken.");
        });
    }

    [Test]
    public async Task A_health_invoice_with_the_health_package_is_issued_and_a_used_up_health_quota_answers_limit_reached()
    {
        using var issuer = await NewIssuerAsync();
        var companyPlanId = await AssignPlanAsync(issuer, new Dictionary<DocumentKind, long>
        {
            [DocumentKind.Invoice] = 0, [DocumentKind.HealthInvoice] = 1,
        });

        using var issued = await PostAsync(issuer.Client, "/api/v1/documents/invoices", HealthInvoice());
        Assert.That(issued.StatusCode, Is.EqualTo(HttpStatusCode.OK), await issued.Content.ReadAsStringAsync());
        await AddUsageAsync(companyPlanId, DocumentKind.HealthInvoice, 1);
        using var exhausted = await PostAsync(issuer.Client, "/api/v1/documents/invoices", HealthInvoice());

        var text = await exhausted.Content.ReadAsStringAsync();
        Assert.That(exhausted.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), text);
        using var json = JsonDocument.Parse(text);
        Assert.That(json.RootElement.GetProperty("code").GetString(), Is.EqualTo("plan.limit_reached"));
        Assert.That(json.RootElement.GetProperty("message").GetString(),
            Is.EqualTo("La empresa ha llegado al limite de documentos del plan por paquetes, por favor renueve su membresia..."));
    }

    [Test]
    public async Task A_standard_invoice_does_not_need_the_health_package()
    {
        using var issuer = await NewIssuerAsync();
        await AssignPlanAsync(issuer, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100 });

        using var response = await PostAsync(issuer.Client, "/api/v1/documents/invoices", Invoice(_ => { }));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task A_standard_invoice_with_only_the_health_package_answers_403_family_not_included()
    {
        using var issuer = await NewIssuerAsync();
        await AssignPlanAsync(issuer, new Dictionary<DocumentKind, long> { [DocumentKind.HealthInvoice] = 100 });

        using var response = await PostAsync(issuer.Client, "/api/v1/documents/invoices", Invoice(_ => { }));

        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), text);
        using var json = JsonDocument.Parse(text);
        Assert.That(json.RootElement.GetProperty("code").GetString(), Is.EqualTo("plan.family_not_included"));
        Assert.That(json.RootElement.GetProperty("message").GetString(), Does.Contain("la factura electrónica y sus notas"));
    }

    // Phase 7b, S2.1: a plan without the support-document quota row answered plan.limit_reached (the quantity was 0); now the
    // family is not in the package. A family that is included with quantity 0 is still used up (plan.limit_reached).
    [Test]
    public async Task A_support_document_with_a_plan_without_it_answers_403_family_not_included()
    {
        using var issuer = await NewIssuerAsync(supportDocument: true);
        await AssignPlanAsync(issuer, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100 });

        using var response = await PostAsync(issuer.Client, SupportRoute, SupportDocument());

        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), text);
        using var json = JsonDocument.Parse(text);
        Assert.That(json.RootElement.GetProperty("code").GetString(), Is.EqualTo("plan.family_not_included"));
        Assert.That(json.RootElement.GetProperty("message").GetString(), Is.EqualTo(
            "El plan de la empresa no incluye el documento soporte y su nota de ajuste. Solicite a su proveedor de ImpiFact que agregue " +
            "ese paquete al plan."));
    }

    [Test]
    public async Task A_support_document_included_with_quantity_zero_still_answers_limit_reached()
    {
        using var issuer = await NewIssuerAsync(supportDocument: true);
        await AssignPlanAsync(issuer, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100, [DocumentKind.SupportDocument] = 0 });

        using var response = await PostAsync(issuer.Client, SupportRoute, SupportDocument());

        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), text);
        using var json = JsonDocument.Parse(text);
        Assert.That(json.RootElement.GetProperty("code").GetString(), Is.EqualTo("plan.limit_reached"));
    }

    [Test]
    public async Task The_test_set_route_does_not_ask_for_the_health_package()
    {
        using var issuer = await NewIssuerAsync();
        await AssignPlanAsync(issuer, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100 });

        using var response = await PostAsync(issuer.Client, $"/api/v1/documents/invoices/test-set/{Guid.NewGuid()}", HealthInvoice());

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    private static byte[] Invoice(Action<JsonObject> change)
    {
        var node = JsonNode.Parse(File.ReadAllBytes(Path.Combine(GoldenIssueTests.GoldenRoot(), "invoice", "single-line-iva19", "input.json")))!
            .AsObject();
        change(node);
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    private static byte[] HealthInvoice() => Invoice(json =>
    {
        json["health_fields"] = JsonNode.Parse("""
            {"invoice_period_start_date":"2026-11-01","invoice_period_end_date":"2026-11-14","health_type_operation_id":1,
             "users_info":[{"provider_code":"1100100001","health_contracting_payment_method_id":4,"health_coverage_id":16,
                            "contract_number":"CUCON-0001","co_payment":"3300.00"}]}
            """);
    });

    private static byte[] SupportDocument() =>
        File.ReadAllBytes(Path.Combine(GoldenIssueTests.GoldenRoot(), "support-document", "resident-seller", "input.json"));

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, byte[] body)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return await client.PostAsync(path, content);
    }

    private static async Task<Issuer> NewIssuerAsync(bool supportDocument = false)
    {
        var (nit, dv) = CompaniesHost.NewNit();
        if (!supportDocument)
        {
            return await IssuerSetup.CreateAsync(nit, dv);
        }

        var issuer = await IssuerSetup.CreateAsync(nit, dv, resolutions: SupportResolutions);
        using var software = await issuer.Client.PutAsJsonAsync($"/api/v1/companies/{nit}/software",
            new { idsupportdocument = "7c1e5a90-2b4d-4f3a-8e6c-1d9b0a2f3c58", pinsupportdocument = "54321" });
        Assert.That(software.StatusCode, Is.EqualTo(HttpStatusCode.OK), await software.Content.ReadAsStringAsync());
        return issuer;
    }

    /// <summary>A package plan with one quota row per family of <paramref name="quotas"/>, assigned to the issuer.</summary>
    private static async Task<Guid> AssignPlanAsync(Issuer issuer, IReadOnlyDictionary<DocumentKind, long> quotas)
    {
        var planId = Interlocked.Increment(ref planSequence);
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        scope.Db.Add(new Plan { Id = planId, Name = $"Paquetes {planId}", Period = PlanPeriod.Package, IsActive = true });
        foreach (var (kind, quantity) in quotas)
        {
            scope.Db.Add(new PlanQuota { PlanId = planId, DocumentKind = kind, Quantity = quantity });
        }

        var companyPlan = new CompanyPlan { CompanyId = issuer.CompanyId, PlanId = planId, StartsAt = Api.Clock.UtcNow.AddDays(-1), IsActive = true };
        scope.Db.Add(companyPlan);
        await scope.Db.SaveChangesAsync();
        return companyPlan.Id;
    }

    private static async Task AddUsageAsync(Guid companyPlanId, DocumentKind kind, long used)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        scope.Db.Add(new PlanUsage { CompanyPlanId = companyPlanId, DocumentKind = kind, Used = used });
        await scope.Db.SaveChangesAsync();
    }

    private static async Task<int> CountDocumentsAsync(Issuer issuer)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        return await CompanyApiTests.Rows<Document>(scope.Db, issuer.CompanyId).CountAsync();
    }
}
