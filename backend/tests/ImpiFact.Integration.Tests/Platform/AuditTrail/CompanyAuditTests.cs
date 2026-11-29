using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;
using ImpiFact.Domain.Identity;
using ImpiFact.Integration.Tests.Companies;
using ImpiFact.Integration.Tests.Protection;
using Microsoft.EntityFrameworkCore;
using static ImpiFact.Integration.Tests.Platform.AuditTrail.Audit;

namespace ImpiFact.Integration.Tests.Platform.AuditTrail;

/// <summary>
/// The audit trail of the company configuration (phase 7b, T3b, S3.4): creation and data, DIAN software (the PIN never,
/// only <c>pin_changed</c>), certificate (subject, issuer and validity only), resolutions, environment and production,
/// deactivation by the platform, the own mail server (never its password, only <c>password_changed</c>) and the logo (its
/// type and size, never the file). A rejected request leaves no row.
/// </summary>
[Category("Integration")]
public sealed class CompanyAuditTests
{
    [Test]
    public async Task Creating_a_company_records_its_data_and_its_initial_api_key_without_the_key_text_or_hash()
    {
        using var platform = await PlatformAsync();

        var company = await CompanyAsync(platform, "AUDITADA CREADA");

        var created = await LogsAsync("company.created", company.Id.ToString());
        Assert.That(created, Has.Count.EqualTo(1));
        AssertLog(created[0], "company.created", "company", company.Id.ToString(), company.Id, ActorKind.Platform, platform.ApiKeyId, platform);
        AssertChanges(created[0], $$"""
            {"nit":"{{company.Nit}}","dv":"{{company.Dv}}","business_name":"AUDITADA CREADA","email":"{{company.Nit}}@example.com",
             "phone":"3216547","address":"CALLE 1 1C 1","merchant_registration":"1234567-12","municipality_id":1006,
             "type_document_identification_id":6,"type_organization_id":1,"type_regime_id":2,"tax_id":15,"language_id":79,
             "country_id":46,"type_currency_id":35,"type_operation_id":10,"type_liability_ids":[7,14]}
            """);
        var key = await QueryAsync(db => db.Set<ApiKey>().IgnoreQueryFilters().SingleAsync(row => row.CompanyId == company.Id));
        var keyLogs = await LogsAsync("api_key.created", key.Id.ToString());
        Assert.That(keyLogs, Has.Count.EqualTo(1));
        AssertLog(keyLogs[0], "api_key.created", "api_key", key.Id.ToString(), company.Id, ActorKind.Platform, platform.ApiKeyId, platform);
        AssertChanges(keyLogs[0], """{"name":"Llave inicial","scopes":["documents:write","documents:read","config:write"],"expires_at":null}""");
        var token = company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter!;
        AssertNoSecret(keyLogs[0], token, key.KeyHash, key.KeyPrefix);
        AssertNoSecret(created[0], token, key.KeyHash);
    }

    [Test]
    public async Task Saving_the_company_again_records_only_the_fields_that_changed_and_an_unchanged_or_rejected_save_writes_nothing()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var path = $"/api/v1/companies/{company.Nit}/{company.Dv}";
        var body = CompanyApiTests.CompanyBody(company.Nit, businessName: $"AUDITORIA {company.Nit}");
        body["address"] = "CARRERA 7 # 8-9";
        body["type_liability_ids"] = new[] { 14 };

        using var update = Client(company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter, company.Key.ApiKeyId);
        using var response = await update.Http.PutAsJsonAsync(path, body);
        using var same = Client(company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter, company.Key.ApiKeyId);
        using var sameResponse = await same.Http.PutAsJsonAsync(path, body);
        body.Remove("email");
        using var rejected = Client(company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter, company.Key.ApiKeyId);
        using var rejectedResponse = await rejected.Http.PutAsJsonAsync(path, body);
        using var byPlatform = await PlatformAsync();
        using var platformResponse = await byPlatform.Http.PostAsJsonAsync(
            path, CompanyApiTests.CompanyBody(company.Nit, businessName: "NUEVA RAZON SOCIAL"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var logs = await LogsAsync("company.updated", company.Id.ToString());
        Assert.That(logs, Has.Count.EqualTo(2));
        AssertLog(logs[0], "company.updated", "company", company.Id.ToString(), company.Id, ActorKind.ApiKey, company.Key.ApiKeyId, update);
        AssertChanges(logs[0], """{"address":"CARRERA 7 # 8-9","type_liability_ids":[14]}""");
        AssertLog(logs[1], "company.updated", "company", company.Id.ToString(), company.Id, ActorKind.Platform, byPlatform.ApiKeyId, byPlatform);
        AssertChanges(logs[1], """{"business_name":"NUEVA RAZON SOCIAL","address":"CALLE 1 1C 1","type_liability_ids":[7,14]}""");
        Assert.Multiple(async () =>
        {
            Assert.That(sameResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(rejectedResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(platformResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await LogsOfAsync(same), Is.Empty, "A save that changes nothing leaves no row.");
            Assert.That(await LogsOfAsync(rejected), Is.Empty);
        });
    }

    [Test]
    public async Task Setting_the_software_records_pin_changed_and_never_the_pin_or_its_cipher()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        const string pin = "75319";

        using var first = Client(company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter, company.Key.ApiKeyId);
        using var firstResponse = await first.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/software", new { id = "soft-auditado", pin, test_set_id = "set-auditado" });
        using var second = Client(company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter, company.Key.ApiKeyId);
        using var secondResponse = await second.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/software", new { url = "https://ejemplo.dian.test/servicio.svc" });
        using var rejected = Client(company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter, company.Key.ApiKeyId);
        using var rejectedResponse = await rejected.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/software", new { id = "otro", pin = "12" });

        Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await firstResponse.Content.ReadAsStringAsync());
        Assert.That(secondResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await secondResponse.Content.ReadAsStringAsync());
        var logs = await LogsAsync("company.software_updated", company.Id.ToString());
        Assert.That(logs, Has.Count.EqualTo(2));
        AssertLog(logs[0], "company.software_updated", "software", company.Id.ToString(), company.Id, ActorKind.ApiKey, company.Key.ApiKeyId, first);
        var software = await QueryAsync(db => db.Set<CompanySoftware>().IgnoreQueryFilters().SingleAsync(row => row.CompanyId == company.Id));
        AssertChanges(logs[0], """
            {"software":[{"document_kind":"invoice","type_environment_id":2,"software_id_changed":true,"pin_changed":true,
              "url":"https://vpfe-hab.dian.gov.co/WcfDianCustomerServices.svc","test_set_id_changed":true}]}
            """);
        AssertChanges(logs[1], """
            {"software":[{"document_kind":"invoice","type_environment_id":2,"url":"https://ejemplo.dian.test/servicio.svc"}]}
            """);
        AssertNoSecret(logs[0], pin, software.PinCipher, "soft-auditado", "set-auditado");
        Assert.Multiple(async () =>
        {
            Assert.That(rejectedResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(rejected), Is.Empty);
        });
    }

    [Test]
    public async Task Uploading_a_certificate_records_its_subject_issuer_and_validity_but_never_the_file_or_its_password()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (ownerId, owner) = await OwnerAsync(platform, company.Id);
        var pfx = Convert.ToBase64String(TestPfx.Rsa());

        using var wrongPassword = Client(owner.Http.DefaultRequestHeaders.Authorization!.Parameter);
        using var wrongResponse = await wrongPassword.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/certificate", new { certificate = pfx, password = "otra-clave" });
        using var response = await owner.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/certificate", new { certificate = pfx, password = TestPfx.Password });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var certificate = await QueryAsync(db => db.Set<Certificate>().IgnoreQueryFilters().SingleAsync(row => row.CompanyId == company.Id));
        var logs = await LogsAsync("company.certificate_uploaded", certificate.Id.ToString());
        Assert.That(logs, Has.Count.EqualTo(1));
        AssertLog(logs[0], "company.certificate_uploaded", "certificate", certificate.Id.ToString(), company.Id, ActorKind.User, ownerId, owner);
        Assert.That(JsonNode.DeepEquals(logs[0].Changes, new JsonObject
        {
            ["subject"] = certificate.Subject,
            ["issuer"] = certificate.Issuer,
            ["not_before"] = JsonSerializer.SerializeToNode(certificate.NotBefore),
            ["not_after"] = JsonSerializer.SerializeToNode(certificate.NotAfter),
        }), Is.True, logs[0].Changes?.ToJsonString());
        AssertNoSecret(logs[0], TestPfx.Password, pfx[..40], certificate.SecretRef);
        Assert.Multiple(async () =>
        {
            Assert.That(wrongResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(wrongPassword), Is.Empty);
        });
    }

    [Test]
    public async Task Resolutions_record_their_creation_their_changed_fields_and_their_next_number_but_not_the_technical_key()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        const string technicalKey = "fc8eac422eba16e22ffd8c6f94b3f40a6e38162c";
        var resolution = new Dictionary<string, object>
        {
            ["type_document_id"] = 1, ["prefix"] = "AUDT", ["resolution"] = "18760000009", ["resolution_date"] = "2019-01-19",
            ["technical_key"] = technicalKey, ["from"] = 1, ["to"] = 5000, ["date_from"] = "2019-01-19", ["date_to"] = "2030-01-19",
        };
        var key = company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter;

        using var create = Client(key, company.Key.ApiKeyId);
        using var created = await create.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/resolution", resolution);
        resolution["to"] = 6000;
        using var update = Client(key, company.Key.ApiKeyId);
        using var updated = await update.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/resolution", resolution);
        using var same = Client(key, company.Key.ApiKeyId);
        using var sameResponse = await same.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/resolution", resolution);
        resolution["prefix"] = "DEMASIADO";
        using var rejected = Client(key, company.Key.ApiKeyId);
        using var rejectedResponse = await rejected.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/resolution", resolution);
        var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("resolution").GetProperty("id").GetGuid();
        using var next = Client(key, company.Key.ApiKeyId);
        using var nextResponse = await next.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/resolutions/{id}/next-number", new { next_number = 25 });
        using var outOfRange = Client(key, company.Key.ApiKeyId);
        using var outOfRangeResponse = await outOfRange.Http.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/resolutions/{id}/next-number", new { next_number = 999999 });

        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.OK), await created.Content.ReadAsStringAsync());
        Assert.That(nextResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await nextResponse.Content.ReadAsStringAsync());
        var creations = await LogsAsync("company.resolution_created", id.ToString());
        var updates = await LogsAsync("company.resolution_updated", id.ToString());
        Assert.That(creations, Has.Count.EqualTo(1));
        Assert.That(updates, Has.Count.EqualTo(2));
        AssertLog(creations[0], "company.resolution_created", "resolution", id.ToString(), company.Id, ActorKind.ApiKey, company.Key.ApiKeyId, create);
        AssertChanges(creations[0], """
            {"type_document_id":1,"type_environment_id":2,"prefix":"AUDT","resolution":"18760000009","resolution_date":"2019-01-19",
             "technical_key_changed":true,"from":1,"to":5000,"date_from":"2019-01-19","date_to":"2030-01-19","is_active":true}
            """);
        AssertLog(updates[0], "company.resolution_updated", "resolution", id.ToString(), company.Id, ActorKind.ApiKey, company.Key.ApiKeyId, update);
        AssertChanges(updates[0], """{"to":6000}""");
        AssertLog(updates[1], "company.resolution_updated", "resolution", id.ToString(), company.Id, ActorKind.ApiKey, company.Key.ApiKeyId, next);
        AssertChanges(updates[1], """{"next_number":25}""");
        AssertNoSecret(creations[0], technicalKey);
        Assert.Multiple(async () =>
        {
            Assert.That(sameResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(rejectedResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(outOfRangeResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(same), Is.Empty, "Saving the same resolution changes nothing.");
            Assert.That(await LogsOfAsync(rejected), Is.Empty);
            Assert.That(await LogsOfAsync(outOfRange), Is.Empty);
        });
    }

    [Test]
    public async Task Switching_to_production_and_back_records_each_change_and_a_refused_switch_writes_nothing()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (ownerId, owner) = await OwnerAsync(platform, company.Id);
        var key = owner.Http.DefaultRequestHeaders.Authorization!.Parameter;

        using var withoutSoftware = Client(key);
        using var refused = await withoutSoftware.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/environment", new { factura_ventas = 1 });
        (await owner.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/software", new { id = "soft-prod", pin = "12345" })).Dispose();
        using var toProduction = Client(key);
        using var production = await toProduction.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/environment", new { factura_ventas = 1 });
        using var again = Client(key);
        using var againResponse = await again.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/environment", new { factura_ventas = 1 });
        using var back = Client(key);
        using var backResponse = await back.Http.PutAsJsonAsync($"/api/v1/companies/{company.Nit}/environment", new { factura_ventas = 2 });

        Assert.That(production.StatusCode, Is.EqualTo(HttpStatusCode.OK), await production.Content.ReadAsStringAsync());
        var switched = await LogsAsync("company.production_switched", company.Id.ToString());
        var changed = await LogsAsync("company.environment_changed", company.Id.ToString());
        Assert.That(switched, Has.Count.EqualTo(1));
        Assert.That(changed, Has.Count.EqualTo(1));
        AssertLog(switched[0], "company.production_switched", "environment", company.Id.ToString(), company.Id, ActorKind.User, ownerId, toProduction);
        AssertChanges(switched[0], """{"type_environment_ids":{"invoice":1}}""");
        AssertLog(changed[0], "company.environment_changed", "environment", company.Id.ToString(), company.Id, ActorKind.User, ownerId, back);
        AssertChanges(changed[0], """{"type_environment_ids":{"invoice":2}}""");
        Assert.Multiple(async () =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(againResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(backResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await LogsOfAsync(withoutSoftware), Is.Empty);
            Assert.That(await LogsOfAsync(again), Is.Empty, "Asking for the environment it already has changes nothing.");
        });
    }

    [Test]
    public async Task Deactivating_and_reactivating_a_company_records_each_change_once()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var path = $"/api/v1/platform/companies/{company.Nit}";

        using var deactivate = await PlatformAsync();
        using var deactivated = await deactivate.Http.PostAsync($"{path}/deactivate", null);
        using var twice = await PlatformAsync();
        using var twiceResponse = await twice.Http.PostAsync($"{path}/deactivate", null);
        using var reactivate = await PlatformAsync();
        using var reactivated = await reactivate.Http.PostAsync($"{path}/reactivate", null);
        using var unknown = await PlatformAsync();
        using var unknownResponse = await unknown.Http.PostAsync("/api/v1/platform/companies/1/deactivate", null);

        Assert.That(deactivated.StatusCode, Is.EqualTo(HttpStatusCode.OK), await deactivated.Content.ReadAsStringAsync());
        var off = await LogsAsync("company.deactivated", company.Id.ToString());
        var on = await LogsAsync("company.reactivated", company.Id.ToString());
        Assert.That(off, Has.Count.EqualTo(1));
        Assert.That(on, Has.Count.EqualTo(1));
        AssertLog(off[0], "company.deactivated", "company", company.Id.ToString(), company.Id, ActorKind.Platform, deactivate.ApiKeyId, deactivate);
        AssertChanges(off[0], """{"is_active":false,"revoked_keys":1}""");
        AssertLog(on[0], "company.reactivated", "company", company.Id.ToString(), company.Id, ActorKind.Platform, reactivate.ApiKeyId, reactivate);
        AssertChanges(on[0], """{"is_active":true}""");
        Assert.Multiple(async () =>
        {
            Assert.That(twiceResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(unknownResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await LogsOfAsync(twice), Is.Empty, "Deactivating an inactive company changes nothing.");
            Assert.That(await LogsOfAsync(unknown), Is.Empty);
        });
    }

    [Test]
    public async Task Saving_the_mail_server_records_the_changed_fields_and_password_changed_but_never_the_password()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        const string password = "Smtp-Clave-Auditada-2026!";
        var path = $"/api/v1/companies/{company.Nit}/mail-settings";
        var token = company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter;
        var body = new Dictionary<string, object?>
        {
            ["host"] = "smtp.empresa.test", ["port"] = 587, ["username"] = "facturacion@empresa.test", ["password"] = password,
            ["encryption"] = "TLS", ["from_address"] = "facturacion@empresa.test", ["from_name"] = "Facturación Empresa",
        };

        using var first = Client(token, company.Key.ApiKeyId);
        using var firstResponse = await first.Http.PutAsJsonAsync(path, body);
        body.Remove("password");
        body["from_name"] = "Facturación Nueva";
        using var second = Client(token, company.Key.ApiKeyId);
        using var secondResponse = await second.Http.PutAsJsonAsync(path, body);
        using var same = Client(token, company.Key.ApiKeyId);
        using var sameResponse = await same.Http.PutAsJsonAsync(path, body);
        body["host"] = "smtp.otro.test";
        using var rejected = Client(token, company.Key.ApiKeyId);
        using var rejectedResponse = await rejected.Http.PutAsJsonAsync(path, body);

        Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await firstResponse.Content.ReadAsStringAsync());
        Assert.That(secondResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await secondResponse.Content.ReadAsStringAsync());
        var logs = await LogsAsync("company.mail_settings_updated", company.Id.ToString());
        Assert.That(logs, Has.Count.EqualTo(2));
        AssertLog(logs[0], "company.mail_settings_updated", "mail_settings", company.Id.ToString(), company.Id, ActorKind.ApiKey, company.Key.ApiKeyId, first);
        AssertChanges(logs[0], """
            {"use_platform_default":false,"host":"smtp.empresa.test","port":587,"username":"facturacion@empresa.test",
             "encryption":"tls","from_address":"facturacion@empresa.test","from_name":"Facturación Empresa","password_changed":true}
            """);
        AssertLog(logs[1], "company.mail_settings_updated", "mail_settings", company.Id.ToString(), company.Id, ActorKind.ApiKey, company.Key.ApiKeyId, second);
        AssertChanges(logs[1], """{"from_name":"Facturación Nueva"}""");
        var cipher = await QueryAsync(db => db.Set<CompanyMailSettings>().IgnoreQueryFilters()
            .Where(row => row.CompanyId == company.Id).Select(row => row.PasswordCipher).SingleAsync());
        AssertNoSecret(logs[0], password, cipher!);
        Assert.Multiple(async () =>
        {
            Assert.That(sameResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(rejectedResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(same), Is.Empty, "Saving the same server changes nothing.");
            Assert.That(await LogsOfAsync(rejected), Is.Empty);
        });
    }

    [Test]
    public async Task Uploading_a_logo_records_its_type_and_size_but_never_the_file()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var path = $"/api/v1/companies/{company.Nit}/logo";
        var token = company.Key.Http.DefaultRequestHeaders.Authorization!.Parameter;

        using var upload = Client(token, company.Key.ApiKeyId);
        using var uploaded = await upload.Http.PutAsync(path, CompanyLogoApiTests.Form(CompanyLogoApiTests.Png, "logo.png", "image/png"));
        using var rejected = Client(token, company.Key.ApiKeyId);
        using var rejectedResponse = await rejected.Http.PutAsync(path, CompanyLogoApiTests.Form([1, 2, 3], "logo.svg", "image/svg+xml"));

        Assert.That(uploaded.StatusCode, Is.EqualTo(HttpStatusCode.OK), await uploaded.Content.ReadAsStringAsync());
        var logs = await LogsAsync("company.logo_updated", company.Id.ToString());
        Assert.That(logs, Has.Count.EqualTo(1));
        AssertLog(logs[0], "company.logo_updated", "logo", company.Id.ToString(), company.Id, ActorKind.ApiKey, company.Key.ApiKeyId, upload);
        AssertChanges(logs[0], $$"""{"content_type":"image/png","size":{{CompanyLogoApiTests.Png.Length}}}""");
        AssertNoSecret(logs[0], Convert.ToBase64String(CompanyLogoApiTests.Png)[..24]);
        Assert.Multiple(async () =>
        {
            Assert.That(rejectedResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(rejected), Is.Empty);
        });
    }
}
