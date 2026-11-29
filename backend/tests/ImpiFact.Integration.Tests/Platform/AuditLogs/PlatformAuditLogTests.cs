using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Platform;
using ImpiFact.Integration.Tests.Companies;
using static ImpiFact.Integration.Tests.Companies.CompanyApiTests;

namespace ImpiFact.Integration.Tests.Platform.AuditLogs;

/// <summary>
/// <c>GET /api/v1/platform/audit-logs</c> (phase 7b, T3, S3.3): the audit viewer of the platform, newest first, paged by
/// id, with its filters, the company of each log and the secrets masked on read. Only for platform credentials. Every
/// test writes its own logs under a random entity type, so the tests do not see each other's rows.
/// </summary>
[Category("Integration")]
public sealed class PlatformAuditLogTests
{
    private const string Path = "/api/v1/platform/audit-logs";

    private static readonly DateTimeOffset Base = new(2026, 1, 10, 15, 0, 0, TimeSpan.Zero);

    private static CompanyApiFactory Api => AuditLogsHost.Api;

    [Test]
    public async Task The_logs_come_newest_first_and_page_by_cursor_with_the_default_and_the_maximum_limit()
    {
        var entity = NewEntityType();
        var ids = new List<long>();
        for (var i = 0; i < 23; i++)
        {
            ids.Add((await SaveAsync(new AuditLog { Action = "a", EntityType = entity, CreatedAt = Base.AddMinutes(i) })).Id);
        }

        using var platform = await PlatformAsync();
        var firstPage = await PageAsync(platform, $"?entity_type={entity}");
        var secondPage = await PageAsync(platform, $"?entity_type={entity}&cursor={Uri.EscapeDataString(firstPage.GetProperty("next_cursor").GetString()!)}");
        var bySmallPages = await PageAsync(platform, $"?entity_type={entity}&limit=1");
        var allAtOnce = await PageAsync(platform, $"?entity_type={entity}&limit=100");

        Assert.Multiple(() =>
        {
            Assert.That(Ids(firstPage), Is.EqualTo(ids.AsEnumerable().Reverse().Take(20)), "20 by default, the newest first.");
            Assert.That(Ids(secondPage), Is.EqualTo(ids.Take(3).Reverse()));
            Assert.That(secondPage.GetProperty("next_cursor").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(Ids(bySmallPages), Is.EqualTo(new[] { ids[^1] }));
            Assert.That(Ids(allAtOnce), Has.Count.EqualTo(23));
            Assert.That(allAtOnce.GetProperty("next_cursor").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });
    }

    [Test]
    public async Task An_item_carries_every_field_and_the_name_and_nit_of_its_company()
    {
        var entity = NewEntityType();
        using var platform = await PlatformAsync();
        var company = await CreateCompanyAsync(platform, $"AUDITADA {entity}");
        var actor = Guid.NewGuid();
        var saved = await SaveAsync(new AuditLog
        {
            CompanyId = company.Id, ActorType = ActorKind.User, ActorId = actor, Action = "company.updated", EntityType = entity,
            EntityId = "e-1", CorrelationId = "corr-1", Ip = "203.0.113.7", UserAgent = "Mozilla/5.0 (pruebas)",
            Changes = new JsonObject { ["business_name"] = new JsonObject { ["old"] = "A", ["new"] = "B" } }, CreatedAt = Base,
        });
        var platformLog = await SaveAsync(new AuditLog { ActorType = ActorKind.Platform, Action = "plan.created", EntityType = entity, CreatedAt = Base.AddMinutes(1) });

        var items = (await PageAsync(platform, $"?entity_type={entity}")).GetProperty("items").EnumerateArray().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(items.Select(item => item.GetProperty("id").GetInt64()), Is.EqualTo(new[] { platformLog.Id, saved.Id }));
            var item = items[1];
            Assert.That(item.GetProperty("created_at").GetDateTimeOffset(), Is.EqualTo(Base));
            Assert.That(item.GetProperty("company_id").GetGuid(), Is.EqualTo(company.Id));
            Assert.That(item.GetProperty("company_name").GetString(), Is.EqualTo($"AUDITADA {entity}"));
            Assert.That(item.GetProperty("company_nit").GetString(), Is.EqualTo(company.Nit));
            Assert.That(item.GetProperty("company_dv").GetString(), Is.EqualTo(company.Dv));
            Assert.That(item.GetProperty("actor_type").GetString(), Is.EqualTo("user"));
            Assert.That(item.GetProperty("actor_id").GetGuid(), Is.EqualTo(actor));
            Assert.That(item.GetProperty("action").GetString(), Is.EqualTo("company.updated"));
            Assert.That(item.GetProperty("entity_type").GetString(), Is.EqualTo(entity));
            Assert.That(item.GetProperty("entity_id").GetString(), Is.EqualTo("e-1"));
            Assert.That(item.GetProperty("correlation_id").GetString(), Is.EqualTo("corr-1"));
            Assert.That(item.GetProperty("ip").GetString(), Is.EqualTo("203.0.113.7"));
            Assert.That(item.GetProperty("user_agent").GetString(), Is.EqualTo("Mozilla/5.0 (pruebas)"));
            Assert.That(SameJson(item.GetProperty("changes"), """{"business_name":{"old":"A","new":"B"}}"""), Is.True, item.GetProperty("changes").GetRawText());
            var platformItem = items[0];
            Assert.That(platformItem.GetProperty("actor_type").GetString(), Is.EqualTo("platform"));
            Assert.That(platformItem.GetProperty("company_id").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(platformItem.GetProperty("company_name").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(platformItem.GetProperty("company_nit").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(platformItem.GetProperty("changes").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });
    }

    [Test]
    public async Task The_secrets_stored_in_the_changes_are_masked_on_read()
    {
        var entity = NewEntityType();
        await SaveAsync(new AuditLog
        {
            Action = "software.saved", EntityType = entity, CreatedAt = Base,
            Changes = new JsonObject
            {
                ["PinCipher"] = "cifrado-del-pin",
                ["software_id"] = "abc-123",
                ["certificate"] = new JsonObject { ["password"] = "clave", ["subject"] = "CN=ACME" },
                ["users"] = new JsonArray(new JsonObject { ["email"] = "a@b.co", ["PasswordHash"] = "hash" }),
                ["refresh_token"] = "rt",
            },
        });
        using var platform = await PlatformAsync();

        using var response = await platform.GetAsync($"{Path}?entity_type={entity}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
            var changes = JsonDocument.Parse(body).RootElement.GetProperty("items")[0].GetProperty("changes");
            Assert.That(SameJson(changes,
                """{"PinCipher":"***","software_id":"abc-123","certificate":"***","users":[{"email":"a@b.co","PasswordHash":"***"}],"refresh_token":"***"}"""),
                Is.True, changes.GetRawText());
            Assert.That(body, Does.Not.Contain("cifrado-del-pin").And.Not.Contain("clave").And.Not.Contain("\"rt\""));
        });
    }

    [Test]
    public async Task The_company_nit_filter_keeps_only_the_logs_of_that_company()
    {
        var entity = NewEntityType();
        using var platform = await PlatformAsync();
        var mine = await CreateCompanyAsync(platform, $"FILTRADA {entity}");
        var other = await CreateCompanyAsync(platform, $"OTRA {entity}");
        var kept = await SaveAsync(new AuditLog { CompanyId = mine.Id, Action = "a", EntityType = entity, CreatedAt = Base });
        await SaveAsync(new AuditLog { CompanyId = other.Id, Action = "a", EntityType = entity, CreatedAt = Base });
        await SaveAsync(new AuditLog { Action = "a", EntityType = entity, CreatedAt = Base });

        var page = await PageAsync(platform, $"?entity_type={entity}&company_nit={mine.Nit}");
        var unknown = await PageAsync(platform, $"?entity_type={entity}&company_nit=1");

        Assert.Multiple(() =>
        {
            Assert.That(Ids(page), Is.EqualTo(new[] { kept.Id }));
            Assert.That(Ids(unknown), Is.Empty, "An unknown NIT lists nothing.");
        });
    }

    [Test]
    public async Task The_action_and_entity_type_filters_are_exact_without_minding_capitals()
    {
        var entity = NewEntityType();
        var kept = await SaveAsync(new AuditLog { Action = "Company.Updated", EntityType = entity, CreatedAt = Base });
        await SaveAsync(new AuditLog { Action = "company.updated.extra", EntityType = entity, CreatedAt = Base });
        await SaveAsync(new AuditLog { Action = "company.created", EntityType = entity, CreatedAt = Base });
        using var platform = await PlatformAsync();

        var page = await PageAsync(platform, $"?entity_type={entity.ToUpperInvariant()}&action=company.updated");

        Assert.That(Ids(page), Is.EqualTo(new[] { kept.Id }));
    }

    [Test]
    public async Task The_actor_type_filter_keeps_only_that_kind_of_actor()
    {
        var entity = NewEntityType();
        await SaveAsync(new AuditLog { ActorType = ActorKind.User, Action = "a", EntityType = entity, CreatedAt = Base });
        var apiKey = await SaveAsync(new AuditLog { ActorType = ActorKind.ApiKey, Action = "a", EntityType = entity, CreatedAt = Base });
        var system = await SaveAsync(new AuditLog { ActorType = ActorKind.System, Action = "a", EntityType = entity, CreatedAt = Base });
        using var platform = await PlatformAsync();

        var keys = await PageAsync(platform, $"?entity_type={entity}&actor_type=api_key");
        var systems = await PageAsync(platform, $"?entity_type={entity}&actor_type=system");

        Assert.Multiple(() =>
        {
            Assert.That(Ids(keys), Is.EqualTo(new[] { apiKey.Id }));
            Assert.That(Ids(systems), Is.EqualTo(new[] { system.Id }));
        });
    }

    [Test]
    public async Task The_date_range_counts_whole_days_of_the_colombian_calendar()
    {
        var entity = NewEntityType();
        // 10-jan 00:00 in Colombia is 05:00 UTC; 12-jan ends at 13-jan 05:00 UTC.
        await SaveAsync(new AuditLog { Action = "a", EntityType = entity, CreatedAt = new DateTimeOffset(2026, 1, 10, 4, 59, 59, TimeSpan.Zero) });
        var first = await SaveAsync(new AuditLog { Action = "a", EntityType = entity, CreatedAt = new DateTimeOffset(2026, 1, 10, 5, 0, 0, TimeSpan.Zero) });
        var last = await SaveAsync(new AuditLog { Action = "a", EntityType = entity, CreatedAt = new DateTimeOffset(2026, 1, 13, 4, 59, 59, TimeSpan.Zero) });
        await SaveAsync(new AuditLog { Action = "a", EntityType = entity, CreatedAt = new DateTimeOffset(2026, 1, 13, 5, 0, 0, TimeSpan.Zero) });
        using var platform = await PlatformAsync();

        var range = await PageAsync(platform, $"?entity_type={entity}&from=2026-01-10&to=2026-01-12");
        var fromOnly = await PageAsync(platform, $"?entity_type={entity}&from=2026-01-13");
        var toOnly = await PageAsync(platform, $"?entity_type={entity}&to=2026-01-09");

        Assert.Multiple(() =>
        {
            Assert.That(Ids(range), Is.EqualTo(new[] { last.Id, first.Id }));
            Assert.That(Ids(fromOnly), Has.Count.EqualTo(1));
            Assert.That(Ids(toOnly), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Invalid_filters_answer_422()
    {
        using var platform = await PlatformAsync();

        var cases = new (string Query, string Field, string Message)[]
        {
            ("cursor=no-es-un-cursor", "cursor", "cursor es inválido."),
            ("limit=0", "limit", "El campo limit debe ser como mínimo 1."),
            ("limit=101", "limit", "El campo limit debe ser como máximo 100."),
            ("from=2026-01-11&to=2026-01-10", "to", "to debe ser una fecha posterior o igual a from."),
            ("from=11-01-2026", "from", "from no es una fecha válida."),
            ("actor_type=robot", "actor_type", "actor_type es inválido."),
            ($"action={new string('a', 101)}", "action", "action no debe ser mayor que 100 caracteres."),
            ($"entity_type={new string('e', 101)}", "entity_type", "entity_type no debe ser mayor que 100 caracteres."),
            ("company_nit=900-1", "company_nit", "company_nit es inválido."),
        };

        foreach (var (query, field, message) in cases)
        {
            using var response = await platform.GetAsync($"{Path}?{query}");
            using var json = await Json(response);
            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity), query);
                Assert.That(json.RootElement.GetProperty("errors").GetProperty(field)[0].GetString(), Is.EqualTo(message), query);
            });
        }
    }

    [Test]
    public async Task A_company_credential_gets_403()
    {
        using var platform = await PlatformAsync();
        var company = await CreateCompanyAsync(platform, "EMPRESA SIN ACCESO AL VISOR");
        using var client = Api.ClientWith(company.Token);
        using var companyKeyWithPlatformScope = await Api.ClientWithNewKeyAsync(company.Id, ApiScopes.Platform);

        using var response = await client.GetAsync(Path);
        using var scoped = await companyKeyWithPlatformScope.GetAsync(Path);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(scoped.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "Even with platform:* a company key is not the platform.");
        });
    }

    /// <summary>Same JSON regardless of key order and spacing: MySQL stores its json column normalised, with sorted keys.</summary>
    private static bool SameJson(JsonElement actual, string expected) =>
        JsonNode.DeepEquals(JsonNode.Parse(actual.GetRawText()), JsonNode.Parse(expected));

    private static string NewEntityType() => "Prueba" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    private static Task<HttpClient> PlatformAsync() => Api.ClientWithNewKeyAsync(null, ApiScopes.Platform);

    private static async Task<AuditLog> SaveAsync(AuditLog log)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        scope.Db.Set<AuditLog>().Add(log);
        await scope.Db.SaveChangesAsync();
        return log;
    }

    private static async Task<JsonElement> PageAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync(Path + query);
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static List<long> Ids(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetInt64()).ToList();

    private static async Task<(Guid Id, string Nit, string Dv, string Token)> CreateCompanyAsync(HttpClient platform, string name)
    {
        var (nit, dv) = CompaniesHost.NewNit();
        using var response = await platform.PostAsJsonAsync($"/api/v1/companies/{nit}/{dv}", CompanyBody(nit, businessName: name));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var json = await Json(response);
        return (json.RootElement.GetProperty("company").GetProperty("id").GetGuid(), nit, dv, json.RootElement.GetProperty("token").GetString()!);
    }
}
