using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImpiFact.Domain.Common;
using static ImpiFact.Integration.Tests.Platform.AuditTrail.Audit;

namespace ImpiFact.Integration.Tests.Platform.AuditTrail;

/// <summary>
/// The audit trail of the plans (phase 7b, T3b, S3.4): creation (by the server id and by the legacy save by id), the
/// changed fields of an update, and the assignment to a company. A rejected request leaves no row.
/// </summary>
[Category("Integration")]
public sealed class PlanAuditTests
{
    [Test]
    public async Task Creating_and_updating_a_plan_records_its_values_and_then_only_what_changed()
    {
        var name = $"Auditado {Guid.NewGuid():N}"[..30];
        using var create = await PlatformAsync();
        using var created = await create.Http.PostAsJsonAsync("/api/v1/plans", new Dictionary<string, object?>
        {
            ["name"] = name, ["qty_docs_invoice"] = 100, ["qty_docs_payroll"] = 5, ["qty_docs_radian"] = 7, ["qty_docs_ds"] = 0,
            ["period"] = 1, ["observations"] = "Plan auditado",
        });
        var body = await created.Content.ReadAsStringAsync();
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created), body);
        var id = JsonDocument.Parse(body).RootElement.GetProperty("plan").GetProperty("id").GetInt32();
        using var update = await PlatformAsync();
        using var updated = await update.Http.PutAsJsonAsync($"/api/v1/plans/{id}", new Dictionary<string, object?>
        {
            ["id"] = id, ["qty_docs_invoice"] = 250, ["qty_docs_payroll"] = 5, ["qty_docs_radian"] = 7, ["qty_docs_ds"] = 0,
            ["period"] = 2, ["observations"] = "Plan auditado",
        });
        using var same = await PlatformAsync();
        using var sameResponse = await same.Http.PutAsJsonAsync($"/api/v1/plans/{id}", new Dictionary<string, object?>
        {
            ["id"] = id, ["qty_docs_invoice"] = 250, ["qty_docs_payroll"] = 5, ["qty_docs_radian"] = 7, ["qty_docs_ds"] = 0,
            ["period"] = 2, ["observations"] = "Plan auditado",
        });
        using var rejected = await PlatformAsync();
        using var rejectedResponse = await rejected.Http.PutAsJsonAsync($"/api/v1/plans/{id}", new { qty_docs_invoice = -1, period = 4 });
        using var byId = await PlatformAsync();
        using var byIdResponse = await byId.Http.PutAsJsonAsync($"/api/v1/plans/{id + 1}", new Dictionary<string, object?>
        {
            ["id"] = id + 1, ["name"] = name[..20] + " por id", ["qty_docs_invoice"] = 1, ["qty_docs_payroll"] = 0,
            ["qty_docs_radian"] = 0, ["qty_docs_ds"] = 0, ["period"] = 3,
        });

        Assert.That(updated.StatusCode, Is.EqualTo(HttpStatusCode.OK), await updated.Content.ReadAsStringAsync());
        Assert.That(byIdResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await byIdResponse.Content.ReadAsStringAsync());
        var creations = await LogsAsync("plan.created", id.ToString());
        var updates = await LogsAsync("plan.updated", id.ToString());
        var byIdCreations = await LogsAsync("plan.created", (id + 1).ToString());
        Assert.That(creations, Has.Count.EqualTo(1));
        Assert.That(updates, Has.Count.EqualTo(1));
        Assert.That(byIdCreations, Has.Count.EqualTo(1));
        AssertLog(creations[0], "plan.created", "plan", id.ToString(), null, ActorKind.Platform, create.ApiKeyId, create);
        AssertChanges(creations[0], $$"""
            {"name":"{{name}}","period":1,"is_active":true,"observations":"Plan auditado","qty_docs_invoice":100,
             "qty_docs_payroll":5,"qty_docs_radian":7,"qty_docs_ds":0}
            """);
        AssertLog(updates[0], "plan.updated", "plan", id.ToString(), null, ActorKind.Platform, update.ApiKeyId, update);
        AssertChanges(updates[0], """{"period":2,"qty_docs_invoice":250}""");
        AssertLog(byIdCreations[0], "plan.created", "plan", (id + 1).ToString(), null, ActorKind.Platform, byId.ApiKeyId, byId);
        Assert.Multiple(async () =>
        {
            Assert.That(sameResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(rejectedResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(same), Is.Empty, "Saving the same values changes nothing.");
            Assert.That(await LogsOfAsync(rejected), Is.Empty);
        });
    }

    [Test]
    public async Task Assigning_a_plan_records_the_plan_and_the_company_and_an_unknown_plan_writes_nothing()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        using var created = await platform.Http.PostAsJsonAsync("/api/v1/plans", new Dictionary<string, object?>
        {
            ["name"] = $"Asignado {Guid.NewGuid():N}"[..30], ["qty_docs_invoice"] = 10, ["qty_docs_payroll"] = 0, ["qty_docs_radian"] = 0,
            ["qty_docs_ds"] = 0, ["period"] = 1,
        });
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("plan").GetProperty("id").GetInt32();

        using var assign = await PlatformAsync();
        using var assigned = await assign.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/plan", new { plan_id = id });
        using var unknown = await PlatformAsync();
        using var unknownResponse = await unknown.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/plan", new { plan_id = 9998 });

        Assert.That(assigned.StatusCode, Is.EqualTo(HttpStatusCode.OK), await assigned.Content.ReadAsStringAsync());
        var logs = await LogsAsync("plan.assigned", id.ToString());
        Assert.That(logs, Has.Count.EqualTo(1));
        AssertLog(logs[0], "plan.assigned", "plan", id.ToString(), company.Id, ActorKind.Platform, assign.ApiKeyId, assign);
        AssertChanges(logs[0], $$"""{"plan_id":{{id}},"starts_at":{{JsonSerializer.Serialize(Audit.Api.Clock.UtcNow)}}}""");
        Assert.Multiple(async () =>
        {
            Assert.That(unknownResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await LogsOfAsync(unknown), Is.Empty);
        });
    }
}
