using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImpiFact.Application.Abstractions;
using ImpiFact.Domain.Billing;
using ImpiFact.Domain.Common;
using ImpiFact.Integration.Tests.Companies;
using Microsoft.EntityFrameworkCore;

// Same namespace as the plan tests so that PlansHost (a namespace-scoped SetUpFixture) starts the API for it.
namespace ImpiFact.Integration.Tests.Plans;

/// <summary>
/// Packages by family on the plan routes through the real API and PostgreSQL (phase 7b, S2 and S2.1): the optional
/// <c>families</c> lists the families the plan includes (one quota row each) and the optional <c>qty_docs_health</c> is the
/// quota of the health-sector invoice package. Without them a plan keeps the four families of the PHP contract.
/// </summary>
[Category("Integration")]
public sealed class PlanPackageApiTests
{
    private static readonly string[] PhpFamilies = ["invoice", "payroll", "support_document", "events"];

    private static CompanyApiFactory Api => PlansHost.Api;

    [Test]
    public async Task Creating_a_plan_with_a_health_quota_adds_the_health_package_to_the_php_families()
    {
        using var platform = await PlansHost.PlatformAsync();

        using var response = await platform.PostAsJsonAsync("/api/v1/plans", Body($"Salud {Guid.NewGuid():N}"[..20], health: 20));

        using var json = await JsonAsync(response, HttpStatusCode.Created);
        var plan = json.RootElement.GetProperty("plan");
        var id = plan.GetProperty("id").GetInt32();
        Assert.Multiple(async () =>
        {
            Assert.That(Families(plan), Is.EqualTo(new[] { "invoice", "payroll", "support_document", "events", "health_invoice" }));
            Assert.That(plan.GetProperty("qty_docs_health").GetInt64(), Is.EqualTo(20));
            Assert.That(await QuotasAsync(id), Is.EqualTo(new[]
            {
                (DocumentKind.Invoice, 100L), (DocumentKind.Payroll, 5L), (DocumentKind.SupportDocument, 3L), (DocumentKind.Events, 7L),
                (DocumentKind.HealthInvoice, 20L),
            }));
        });
    }

    [Test]
    public async Task A_plan_without_the_new_fields_keeps_the_four_php_families_and_no_health_package()
    {
        using var platform = await PlansHost.PlatformAsync();

        using var response = await platform.PostAsJsonAsync("/api/v1/plans", Body($"Clasico {Guid.NewGuid():N}"[..20]));

        using var json = await JsonAsync(response, HttpStatusCode.Created);
        var plan = json.RootElement.GetProperty("plan");
        Assert.Multiple(async () =>
        {
            Assert.That(Families(plan), Is.EqualTo(PhpFamilies));
            Assert.That(plan.GetProperty("qty_docs_health").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(await QuotasAsync(plan.GetProperty("id").GetInt32()), Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task Updating_with_families_keeps_only_those_quota_rows_and_a_later_php_update_keeps_the_families()
    {
        using var platform = await PlansHost.PlatformAsync();
        var id = await CreateAsync(platform, health: 2);

        using var packaged = await platform.PutAsJsonAsync($"/api/v1/plans/{id}",
            Body(null, health: 5, families: ["invoice", "health_invoice"]));
        using var packagedJson = await JsonAsync(packaged, HttpStatusCode.OK);
        var afterPackage = await QuotasAsync(id);
        using var php = await platform.PutAsJsonAsync($"/api/v1/plans/{id}", Body(null, invoices: 300));
        using var phpJson = await JsonAsync(php, HttpStatusCode.OK);

        var packagedPlan = packagedJson.RootElement.GetProperty("plan");
        var phpPlan = phpJson.RootElement.GetProperty("plan");
        Assert.Multiple(async () =>
        {
            Assert.That(Families(packagedPlan), Is.EqualTo(new[] { "invoice", "health_invoice" }));
            Assert.That(packagedPlan.GetProperty("qty_docs_health").GetInt64(), Is.EqualTo(5));
            Assert.That(packagedPlan.GetProperty("qty_docs_ds").GetInt64(), Is.Zero);
            Assert.That(afterPackage, Is.EqualTo(new[] { (DocumentKind.Invoice, 100L), (DocumentKind.HealthInvoice, 5L) }));
            Assert.That(Families(phpPlan), Is.EqualTo(new[] { "invoice", "health_invoice" }), "A body without families keeps the package.");
            Assert.That(phpPlan.GetProperty("qty_docs_invoice").GetInt64(), Is.EqualTo(300));
            Assert.That(phpPlan.GetProperty("qty_docs_health").GetInt64(), Is.EqualTo(5));
            Assert.That(await QuotasAsync(id), Is.EqualTo(new[] { (DocumentKind.Invoice, 300L), (DocumentKind.HealthInvoice, 5L) }));
        });
    }

    [Test]
    public async Task The_plan_list_shows_the_families_of_each_plan()
    {
        using var platform = await PlansHost.PlatformAsync();
        var id = await CreateAsync(platform, health: 4, families: ["support_document", "health_invoice"]);

        using var response = await platform.GetAsync($"/api/v1/plans/{id}");

        using var json = await JsonAsync(response, HttpStatusCode.OK);
        var plan = json.RootElement.GetProperty("data");
        Assert.That(Families(plan), Is.EqualTo(new[] { "support_document", "health_invoice" }));
        Assert.That(plan.GetProperty("qty_docs_health").GetInt64(), Is.EqualTo(4));
    }

    [Test]
    public async Task Invalid_families_and_health_quota_answer_422_field_by_field()
    {
        using var platform = await PlansHost.PlatformAsync();

        using var unknown = await platform.PostAsJsonAsync("/api/v1/plans", Body("Invalido A", families: ["invoice", "radian"]));
        using var empty = await platform.PostAsJsonAsync("/api/v1/plans", Body("Invalido B", families: []));
        using var noHealth = await platform.PostAsJsonAsync("/api/v1/plans", Body("Invalido C", families: ["health_invoice"]));
        using var negative = await platform.PutAsJsonAsync("/api/v1/plans/990", Body("Invalido D", health: -1));

        using var unknownJson = await JsonAsync(unknown, HttpStatusCode.UnprocessableEntity);
        using var emptyJson = await JsonAsync(empty, HttpStatusCode.UnprocessableEntity);
        using var noHealthJson = await JsonAsync(noHealth, HttpStatusCode.UnprocessableEntity);
        using var negativeJson = await JsonAsync(negative, HttpStatusCode.UnprocessableEntity);
        Assert.Multiple(() =>
        {
            Assert.That(Error(unknownJson, "families"), Is.EqualTo(
                "families es inválido. Use invoice, payroll, support_document, events o health_invoice."));
            Assert.That(Error(emptyJson, "families"), Is.EqualTo("El campo families debe tener al menos una familia."));
            Assert.That(Error(noHealthJson, "qty_docs_health"), Is.EqualTo(
                "El campo qty docs health es obligatorio cuando families incluye health_invoice."));
            Assert.That(Error(negativeJson, "qty_docs_health"), Is.EqualTo("qty docs health debe tener entre 1 y 10 dígitos."));
        });
    }

    [Test]
    public async Task The_dashboard_plan_lists_the_families_of_the_current_plan()
    {
        using var platform = await PlansHost.PlatformAsync();
        using var company = await PlansHost.CreateCompanyAsync(platform);
        using var withoutPlan = await company.Client.GetAsync("/api/v1/dashboard/summary");
        using var withoutPlanJson = await JsonAsync(withoutPlan, HttpStatusCode.OK);
        var id = await CreateAsync(platform, health: 3, families: ["invoice", "health_invoice"]);
        using var assigned = await platform.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/plan", new { plan_id = id });
        Assert.That(assigned.StatusCode, Is.EqualTo(HttpStatusCode.OK), await assigned.Content.ReadAsStringAsync());

        using var response = await company.Client.GetAsync("/api/v1/dashboard/summary");

        using var json = await JsonAsync(response, HttpStatusCode.OK);
        Assert.Multiple(() =>
        {
            Assert.That(withoutPlanJson.RootElement.GetProperty("plan").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(Families(json.RootElement.GetProperty("plan")), Is.EqualTo(new[] { "invoice", "health_invoice" }));
        });
    }

    private static Dictionary<string, object?> Body(string? name, long invoices = 100, long? health = null, string[]? families = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["qty_docs_invoice"] = invoices, ["qty_docs_payroll"] = 5, ["qty_docs_radian"] = 7, ["qty_docs_ds"] = 3, ["period"] = 3,
        };
        if (name is not null)
        {
            body["name"] = name;
        }

        if (health is not null)
        {
            body["qty_docs_health"] = health;
        }

        if (families is not null)
        {
            body["families"] = families;
        }

        return body;
    }

    private static async Task<int> CreateAsync(HttpClient platform, long? health = null, string[]? families = null)
    {
        using var response = await platform.PostAsJsonAsync("/api/v1/plans", Body($"Paquete {Guid.NewGuid():N}"[..20], health: health, families: families));
        using var json = await JsonAsync(response, HttpStatusCode.Created);
        return json.RootElement.GetProperty("plan").GetProperty("id").GetInt32();
    }

    private static string[] Families(JsonElement plan) =>
        plan.GetProperty("families").EnumerateArray().Select(family => family.GetString()!).ToArray();

    private static string? Error(JsonDocument json, string field) =>
        json.RootElement.GetProperty("errors").TryGetProperty(field, out var messages) ? messages[0].GetString() : json.RootElement.ToString();

    private static async Task<List<(DocumentKind, long)>> QuotasAsync(int planId)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        var rows = await scope.Db.Set<PlanQuota>().AsNoTracking().Where(row => row.PlanId == planId).OrderBy(row => row.DocumentKind)
            .Select(row => new { row.DocumentKind, row.Quantity }).ToListAsync();
        return rows.Select(row => (row.DocumentKind, row.Quantity)).ToList();
    }

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(expected), text);
        return JsonDocument.Parse(text);
    }
}
