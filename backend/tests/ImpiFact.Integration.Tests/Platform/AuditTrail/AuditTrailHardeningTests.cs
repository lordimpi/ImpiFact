using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Identity;
using ImpiFact.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using static ImpiFact.Integration.Tests.Platform.AuditTrail.Audit;

namespace ImpiFact.Integration.Tests.Platform.AuditTrail;

/// <summary>
/// Regression tests from the independent verifier of the audit trail and its viewer (phase 7b, T3c, S3.3 and S3.4): the
/// request origin cannot be spoofed or overflow its column, failed logins of an existing user each leave one row and unknown
/// emails none, only the platform reads the viewer, its filters and cursor are not injectable, unusual secret names are
/// masked when read, and the DIAN software identifiers are recorded only as <c>*_changed</c> flags.
/// </summary>
[Category("Integration")]
public sealed class AuditTrailHardeningTests
{
    private const string Viewer = "/api/v1/platform/audit-logs";

    [Test]
    public async Task A_forwarded_for_header_from_an_untrusted_remote_is_ignored_and_a_long_user_agent_is_cut()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (userId, email) = await UserAsync(platform, company.Id);
        using var client = Client();
        client.Http.DefaultRequestHeaders.Add("X-Forwarded-For", "1.2.3.4");
        client.Http.DefaultRequestHeaders.UserAgent.Clear();
        client.Http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", new string('a', 5000));

        using var response = await client.Http.PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password, company_id = company.Id });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var logs = await LogsAsync("auth.login_succeeded", userId.ToString());
        Assert.That(logs, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(logs[0].Ip, Is.EqualTo(AuditClient.Ip));
            Assert.That(logs[0].UserAgent, Is.EqualTo(new string('a', 300)));
        });
    }

    [Test]
    public async Task Every_failed_login_of_an_existing_user_leaves_one_row_and_an_unknown_email_leaves_none()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (userId, email) = await UserAsync(platform, company.Id);
        using var client = Client();
        const int attempts = 12;

        for (var i = 0; i < attempts; i++)
        {
            using var known = await client.Http.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Clave-Equivocada-1" });
            using var unknown = await client.Http.PostAsJsonAsync(
                "/api/v1/auth/login", new { email = $"nadie-{Guid.NewGuid():N}@example.com", password = "Clave-Equivocada-1" });
            Assert.That(known.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        var failed = await EventuallyAsync("auth.login_failed", userId.ToString(), attempts);
        var others = await QueryAsync(db => db.Set<AuditLog>().AsNoTracking()
            .Where(row => row.CorrelationId == client.CorrelationId && row.EntityId != userId.ToString())
            .CountAsync());
        Assert.Multiple(() =>
        {
            Assert.That(failed, Has.Count.EqualTo(attempts), "One row per failed login of the existing user.");
            Assert.That(others, Is.Zero, "An unknown email leaves no row.");
        });
    }

    [Test]
    public async Task Only_a_platform_credential_reads_the_viewer()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (_, ownerEmail) = await UserAsync(platform, company.Id);
        using var ownerInCompany = await SessionAsync(ownerEmail, company.Id);
        using var ownerWithoutCompany = await SessionAsync(ownerEmail);
        var adminEmail = $"admin-{Guid.NewGuid():N}@example.com";
        using (var created = await platform.Http.PostAsJsonAsync(
                   "/api/v1/users", new { email = adminEmail, password = Password, name = "Admin", role = RoleNames.PlatformAdmin }))
        {
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created), await created.Content.ReadAsStringAsync());
        }

        using var admin = await SessionAsync(adminEmail);
        using var anonymous = Client();
        var callers = new (string Name, AuditClient Client, HttpStatusCode Expected)[]
        {
            ("owner in the company", ownerInCompany, HttpStatusCode.Forbidden),
            ("owner without a company", ownerWithoutCompany, HttpStatusCode.Forbidden),
            ("company api key", company.Key, HttpStatusCode.Forbidden),
            ("anonymous", anonymous, HttpStatusCode.Unauthorized),
            ("platform admin", admin, HttpStatusCode.OK),
            ("platform api key", platform, HttpStatusCode.OK),
        };

        var results = new List<(string Name, HttpStatusCode Status, HttpStatusCode Expected)>();
        foreach (var (name, caller, expected) in callers)
        {
            using var response = await caller.Http.GetAsync(Viewer);
            results.Add((name, response.StatusCode, expected));
        }

        Assert.Multiple(() =>
        {
            foreach (var (name, status, expected) in results)
            {
                Assert.That(status, Is.EqualTo(expected), name);
            }
        });
    }

    [Test]
    public async Task Filters_and_the_cursor_are_not_injectable_and_never_fail_with_a_server_error()
    {
        using var platform = await PlatformAsync();
        var marker = "probe" + Guid.NewGuid().ToString("N")[..10];
        await using (var scope = Audit.Api.OpenScope(null, null, ActorType.System))
        {
            scope.Db.Set<AuditLog>().Add(new AuditLog { Action = "x", EntityType = marker, CreatedAt = Audit.Api.Clock.UtcNow });
            await scope.Db.SaveChangesAsync();
        }

        var cases = new[]
        {
            "?action=%25", "?action=_", "?entity_type=" + Uri.EscapeDataString("' or 1=1 --"), "?company_nit=%25", "?company_nit=1%20or%201=1",
            "?actor_type=USER", "?cursor=" + Cursor("0"), "?cursor=" + Cursor("-5"), "?cursor=" + Cursor("1;drop table audit_logs"),
            "?cursor=!!!", "?cursor=" + Cursor("9223372036854775807"), "?cursor=" + Cursor(" 12"), "?limit=0", "?limit=101", "?limit=abc",
            "?from=2026-02-30", "?to=9999-12-31",
        };
        var statuses = new List<(string Query, HttpStatusCode Status)>();
        foreach (var query in cases)
        {
            using var response = await platform.Http.GetAsync(Viewer + query);
            statuses.Add((query, response.StatusCode));
        }

        using var wildcard = await platform.Http.GetAsync(Viewer + "?entity_type=probe%25");
        var wildcardItems = JsonDocument.Parse(await wildcard.Content.ReadAsStringAsync()).RootElement.GetProperty("items").GetArrayLength();
        using var exact = await platform.Http.GetAsync(Viewer + "?entity_type=" + marker);
        var exactItems = JsonDocument.Parse(await exact.Content.ReadAsStringAsync()).RootElement.GetProperty("items").GetArrayLength();
        Assert.Multiple(() =>
        {
            foreach (var (query, status) in statuses)
            {
                Assert.That((int)status, Is.LessThan(500), query);
            }

            Assert.That(wildcardItems, Is.Zero, "A filter is an exact match, never a LIKE pattern.");
            Assert.That(exactItems, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task The_viewer_masks_unusual_secret_names_stored_in_a_row()
    {
        using var platform = await PlatformAsync();
        var marker = "probe" + Guid.NewGuid().ToString("N")[..10];
        await using (var scope = Audit.Api.OpenScope(null, null, ActorType.System))
        {
            scope.Db.Set<AuditLog>().Add(new AuditLog
            {
                Action = "x", EntityType = marker, CreatedAt = Audit.Api.Clock.UtcNow,
                Changes = new JsonObject
                {
                    ["PINCode"] = "1111", ["SOFTWAREPIN"] = "2222", ["clave"] = "3333", ["contrasena"] = "4444",
                    ["technical_key"] = "5555", ["pins"] = new JsonArray("6666"), ["pin"] = true, ["key"] = "8888",
                    ["certificate_base64"] = "9999", ["Pin"] = "0000", ["revoked_keys"] = 2,
                },
            });
            await scope.Db.SaveChangesAsync();
        }

        using var response = await platform.Http.GetAsync(Viewer + "?entity_type=" + marker);
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        var changes = JsonNode.Parse(JsonDocument.Parse(body).RootElement.GetProperty("items")[0].GetProperty("changes").GetRawText());
        Assert.That(JsonNode.DeepEquals(changes, JsonNode.Parse("""
            {"PINCode":"***","SOFTWAREPIN":"***","clave":"***","contrasena":"***","technical_key":"***","pins":"***","pin":true,
             "key":"***","certificate_base64":"***","Pin":"***","revoked_keys":2}
            """)), Is.True, changes?.ToJsonString());
    }

    [Test]
    public async Task The_software_row_records_only_that_the_software_id_and_test_set_id_changed_and_a_rejected_upload_writes_nothing()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var token = company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter;
        using var first = Client(token, company.Key.ApiKeyId);
        using var firstResponse = await first.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/software", new { id = "SOFT-SECRETO-ID", pin = "75319", test_set_id = "TESTSET-SECRETO" });
        using var same = Client(token, company.Key.ApiKeyId);
        using var sameResponse = await same.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/software", new { test_set_id = "TESTSET-SECRETO" });
        using var other = Client(token, company.Key.ApiKeyId);
        using var otherResponse = await other.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/software", new { test_set_id = "OTRO-TESTSET-SECRETO" });

        Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await firstResponse.Content.ReadAsStringAsync());
        Assert.That(otherResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await otherResponse.Content.ReadAsStringAsync());
        var logs = await LogsAsync("company.software_updated", company.Id.ToString());
        Assert.That(logs, Has.Count.EqualTo(2));
        AssertChanges(logs[0], """
            {"software":[{"document_kind":"invoice","type_environment_id":2,"software_id_changed":true,"pin_changed":true,
              "url":"https://vpfe-hab.dian.gov.co/WcfDianCustomerServices.svc","test_set_id_changed":true}]}
            """);
        AssertChanges(logs[1], """{"software":[{"document_kind":"invoice","type_environment_id":2,"test_set_id_changed":true}]}""");
        AssertNoSecret(logs[0], "SOFT-SECRETO-ID", "TESTSET-SECRETO");
        AssertNoSecret(logs[1], "SOFT-SECRETO-ID", "OTRO-TESTSET-SECRETO");
        using var viewer = await platform.Http.GetAsync(Viewer + "?action=company.software_updated&company_nit=" + company.Nit);
        var body = await viewer.Content.ReadAsStringAsync();

        using var bad = Client(token, company.Key.ApiKeyId);
        using var badResponse = await bad.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/certificate", new { certificate = Convert.ToBase64String(new byte[] { 1, 2, 3 }), password = "x" });
        Assert.Multiple(async () =>
        {
            Assert.That(sameResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await LogsOfAsync(same), Is.Empty, "Sending the same test set id changes nothing.");
            Assert.That(viewer.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
            Assert.That(body, Does.Not.Contain("SECRETO"));
            Assert.That(badResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(bad), Is.Empty);
        });
    }

    /// <summary>Un cursor armado a mano: el texto en Base64 para URL, sin relleno.</summary>
    private static string Cursor(string text) =>
        Convert.ToBase64String(Encoding.ASCII.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
