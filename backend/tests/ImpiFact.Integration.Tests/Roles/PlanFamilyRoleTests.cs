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
using ImpiFact.Domain.Identity;
using ImpiFact.Integration.Tests.Companies;
using ImpiFact.Integration.Tests.DocumentIssue;
using Microsoft.EntityFrameworkCore;

namespace ImpiFact.Integration.Tests.Roles;

/// <summary>
/// Plan packages and staff roles together (phase 7b, S2.1 x S5.1): the plan package gate applies to every staff role and every entry path, so a
/// billing assistant never issues a health invoice when the plan excludes the health family, neither by the issue route nor
/// through a batch; an administrator gets the same 403 for a support document outside the package.
/// </summary>
[TestFixture]
[Category("Integration")]
public sealed class PlanFamilyRoleTests
{
    private const string HealthNotIncluded =
        "El plan de la empresa no incluye la factura del sector salud. Solicite a su proveedor de ImpiFact que agregue ese paquete al plan.";

    private static int planSequence = 7100;

    [Test]
    public async Task A_billing_assistant_gets_403_family_not_included_for_a_health_invoice_outside_the_plan()
    {
        using var company = await StaffCompany.CreateAsync();
        await AssignPlanAsync(company, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100 });
        using var assistant = await company.SessionAsync(RoleNames.BillingAssistant);

        using var health = await PostAsync(assistant, "/api/v1/documents/invoices", HealthInvoice());
        var healthText = await health.Content.ReadAsStringAsync();
        using var standard = await PostAsync(assistant, "/api/v1/documents/invoices", Invoice(_ => { }));

        Assert.Multiple(async () =>
        {
            Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), healthText);
            using var json = JsonDocument.Parse(healthText);
            Assert.That(json.RootElement.GetProperty("code").GetString(), Is.EqualTo("plan.family_not_included"));
            Assert.That(json.RootElement.GetProperty("message").GetString(), Is.EqualTo(HealthNotIncluded));
            Assert.That(standard.StatusCode, Is.EqualTo(HttpStatusCode.OK), await standard.Content.ReadAsStringAsync());
            Assert.That(await CountDocumentsAsync(company), Is.EqualTo(1), "Only the standard invoice is stored.");
        });
    }

    [Test]
    public async Task A_billing_assistant_gets_403_family_not_included_for_a_health_invoice_added_to_a_batch()
    {
        using var company = await StaffCompany.CreateAsync();
        await AssignPlanAsync(company, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100 });
        using var assistant = await company.SessionAsync(RoleNames.BillingAssistant);
        using var batch = await assistant.PostAsJsonAsync("/api/v1/documents/batches", new { name = $"batch-{company.Nit}" });
        var batchBody = await StaffCompany.ReadAsync(batch);
        Assert.That(batch.StatusCode, Is.EqualTo(HttpStatusCode.Created), batchBody.GetRawText());
        var batchId = batchBody.GetProperty("id").GetGuid();

        using var added = await PostAsync(assistant, $"/api/v1/documents/batches/{batchId}/documents/invoice", HealthInvoice());
        var text = await added.Content.ReadAsStringAsync();

        Assert.That(added.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), text);
        using var json = JsonDocument.Parse(text);
        Assert.That(json.RootElement.GetProperty("code").GetString(), Is.EqualTo("plan.family_not_included"));
    }

    [Test]
    public async Task A_billing_assistant_with_the_health_package_issues_a_health_invoice()
    {
        using var company = await StaffCompany.CreateAsync();
        await AssignPlanAsync(company, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100, [DocumentKind.HealthInvoice] = 5 });
        using var assistant = await company.SessionAsync(RoleNames.BillingAssistant);

        using var health = await PostAsync(assistant, "/api/v1/documents/invoices", HealthInvoice());

        Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.OK), await health.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task An_accountant_is_refused_by_scope_before_the_plan_is_read()
    {
        using var company = await StaffCompany.CreateAsync();
        await AssignPlanAsync(company, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 100 });
        using var accountant = await company.SessionAsync(RoleNames.Accountant);

        using var health = await PostAsync(accountant, "/api/v1/documents/invoices", HealthInvoice());

        Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        var text = await health.Content.ReadAsStringAsync();
        Assert.That(text, Does.Not.Contain("plan.family_not_included"), text);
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

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, byte[] body)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return await client.PostAsync(path, content);
    }

    private static async Task AssignPlanAsync(StaffCompany company, IReadOnlyDictionary<DocumentKind, long> quotas)
    {
        var planId = Interlocked.Increment(ref planSequence);
        await using var scope = StaffRolesHost.Api.OpenScope(null, null, ActorType.System);
        scope.Db.Add(new Plan { Id = planId, Name = $"Plan {planId}", Period = PlanPeriod.Package, IsActive = true });
        foreach (var (kind, quantity) in quotas)
        {
            scope.Db.Add(new PlanQuota { PlanId = planId, DocumentKind = kind, Quantity = quantity });
        }

        scope.Db.Add(new CompanyPlan
        {
            CompanyId = company.CompanyId, PlanId = planId, StartsAt = StaffRolesHost.Api.Clock.UtcNow.AddDays(-1), IsActive = true,
        });
        await scope.Db.SaveChangesAsync();
    }

    private static async Task<int> CountDocumentsAsync(StaffCompany company)
    {
        await using var scope = StaffRolesHost.Api.OpenScope(null, null, ActorType.System);
        return await CompanyApiTests.Rows<Document>(scope.Db, company.CompanyId).CountAsync();
    }
}
