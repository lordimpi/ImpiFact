using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Identity;
using Microsoft.EntityFrameworkCore;
using static ImpiFact.Integration.Tests.Platform.AuditTrail.Audit;

namespace ImpiFact.Integration.Tests.Platform.AuditTrail;

/// <summary>
/// The audit trail of users, roles and API keys (phase 7b, T3b, S3.4), from the owner side and the platform side. A
/// rejected request leaves no row, and no row carries a password, a key or a hash.
/// </summary>
[Category("Integration")]
public sealed class IdentityAuditTests
{
    [Test]
    public async Task Creating_users_records_who_created_them_and_never_the_password_and_a_refused_creation_writes_nothing()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);

        var (ownerId, ownerEmail) = await UserAsync(platform, company.Id);
        using var owner = await SessionAsync(ownerEmail, company.Id);
        using var created = await owner.Http.PostAsJsonAsync(
            "/api/v1/users", new { email = $"vendedor-{Guid.NewGuid():N}@example.com", password = Password, name = "Vendedor", phone = "3001234567", role = RoleNames.Seller });
        var sellerBody = await created.Content.ReadAsStringAsync();
        using var duplicated = Client(owner.Http.DefaultRequestHeaders.Authorization!.Parameter);
        using var duplicatedResponse = await duplicated.Http.PostAsJsonAsync(
            "/api/v1/users", new { email = ownerEmail, password = Password, name = "Otra", role = RoleNames.Seller });

        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created), sellerBody);
        var seller = JsonDocument.Parse(sellerBody).RootElement;
        var sellerId = seller.GetProperty("id").GetGuid();
        var byPlatform = await LogsAsync("user.created", ownerId.ToString());
        var byOwner = await LogsAsync("user.created", sellerId.ToString());
        Assert.That(byPlatform, Has.Count.EqualTo(1));
        Assert.That(byOwner, Has.Count.EqualTo(1));
        AssertLog(byPlatform[0], "user.created", "user", ownerId.ToString(), company.Id, ActorKind.Platform, platform.ApiKeyId, platform);
        AssertChanges(byPlatform[0], $$"""{"email":"{{ownerEmail}}","name":"Usuaria Auditoría","phone":null,"role":"owner"}""");
        AssertLog(byOwner[0], "user.created", "user", sellerId.ToString(), company.Id, ActorKind.User, ownerId, owner);
        AssertChanges(byOwner[0], $$"""
            {"email":"{{seller.GetProperty("email").GetString()}}","name":"Vendedor","phone":"3001234567","role":"seller"}
            """);
        var hash = await QueryAsync(db => db.Set<User>().Where(row => row.Id == sellerId).Select(row => row.PasswordHash).SingleAsync());
        AssertNoSecret(byOwner[0], Password, hash);
        Assert.Multiple(async () =>
        {
            Assert.That(duplicatedResponse.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await LogsOfAsync(duplicated), Is.Empty);
        });
    }

    [Test]
    public async Task Changing_a_role_and_deactivating_and_reactivating_a_membership_record_one_row_each_and_a_broken_rule_writes_nothing()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (ownerId, owner) = await OwnerAsync(platform, company.Id);
        var (otherId, _) = await UserAsync(platform, company.Id);
        var path = $"/api/v1/companies/{company.Nit}/users";

        using var demote = Client(owner.Http.DefaultRequestHeaders.Authorization!.Parameter);
        using var demoted = await demote.Http.PatchAsJsonAsync($"{path}/{otherId}", new { role = RoleNames.Seller });
        using var deactivate = await PlatformAsync();
        using var deactivated = await deactivate.Http.PatchAsJsonAsync($"{path}/{otherId}", new { is_active = false });
        using var reactivate = await PlatformAsync();
        using var reactivated = await reactivate.Http.PatchAsJsonAsync($"{path}/{otherId}", new { is_active = true, role = RoleNames.Owner });
        using var same = await PlatformAsync();
        using var sameResponse = await same.Http.PatchAsJsonAsync($"{path}/{otherId}", new { role = RoleNames.Owner });
        using var self = Client(owner.Http.DefaultRequestHeaders.Authorization!.Parameter);
        using var selfResponse = await self.Http.PatchAsJsonAsync($"{path}/{ownerId}", new { is_active = false });

        Assert.That(demoted.StatusCode, Is.EqualTo(HttpStatusCode.OK), await demoted.Content.ReadAsStringAsync());
        Assert.That(reactivated.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reactivated.Content.ReadAsStringAsync());
        var roles = await LogsAsync("user.role_changed", otherId.ToString());
        var off = await LogsAsync("user.deactivated", otherId.ToString());
        var on = await LogsAsync("user.reactivated", otherId.ToString());
        Assert.That(roles, Has.Count.EqualTo(2));
        Assert.That(off, Has.Count.EqualTo(1));
        Assert.That(on, Has.Count.EqualTo(1));
        AssertLog(roles[0], "user.role_changed", "user", otherId.ToString(), company.Id, ActorKind.User, ownerId, demote);
        AssertChanges(roles[0], """{"role":"seller"}""");
        AssertLog(off[0], "user.deactivated", "user", otherId.ToString(), company.Id, ActorKind.Platform, deactivate.ApiKeyId, deactivate);
        AssertChanges(off[0], """{"is_active":false}""");
        AssertLog(on[0], "user.reactivated", "user", otherId.ToString(), company.Id, ActorKind.Platform, reactivate.ApiKeyId, reactivate);
        AssertChanges(on[0], """{"is_active":true}""");
        AssertLog(roles[1], "user.role_changed", "user", otherId.ToString(), company.Id, ActorKind.Platform, reactivate.ApiKeyId, reactivate);
        AssertChanges(roles[1], """{"role":"owner"}""");
        Assert.Multiple(async () =>
        {
            Assert.That(sameResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(selfResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(same), Is.Empty, "Setting the role it already has changes nothing.");
            Assert.That(await LogsOfAsync(self), Is.Empty);
        });
    }

    [Test]
    public async Task Creating_and_revoking_an_api_key_records_its_name_and_scopes_but_never_its_text_prefix_or_hash()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (ownerId, owner) = await OwnerAsync(platform, company.Id);

        using var created = await owner.Http.PostAsJsonAsync(
            "/api/v1/api-keys", new { name = "ERP auditado", scopes = new[] { ApiScopes.DocumentsRead } });
        var body = await created.Content.ReadAsStringAsync();
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created), body);
        var key = JsonDocument.Parse(body).RootElement;
        var keyId = key.GetProperty("id").GetGuid();
        using var refused = Client(owner.Http.DefaultRequestHeaders.Authorization!.Parameter);
        using var refusedResponse = await refused.Http.PostAsJsonAsync("/api/v1/api-keys", new { name = "Plataforma", scopes = new[] { ApiScopes.Platform } });
        using var revoke = Client(owner.Http.DefaultRequestHeaders.Authorization!.Parameter);
        using var revoked = await revoke.Http.DeleteAsync($"/api/v1/api-keys/{keyId}");
        using var again = Client(owner.Http.DefaultRequestHeaders.Authorization!.Parameter);
        using var againResponse = await again.Http.DeleteAsync($"/api/v1/api-keys/{keyId}");
        using var platformKey = await platform.Http.PostAsJsonAsync("/api/v1/api-keys", new { name = "Otra plataforma", scopes = new[] { ApiScopes.Platform } });
        var platformKeyId = JsonDocument.Parse(await platformKey.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        Assert.That(revoked.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var creations = await LogsAsync("api_key.created", keyId.ToString());
        var revocations = await LogsAsync("api_key.revoked", keyId.ToString());
        var platformCreations = await LogsAsync("api_key.created", platformKeyId.ToString());
        Assert.That(creations, Has.Count.EqualTo(1));
        Assert.That(revocations, Has.Count.EqualTo(1));
        Assert.That(platformCreations, Has.Count.EqualTo(1));
        AssertLog(creations[0], "api_key.created", "api_key", keyId.ToString(), company.Id, ActorKind.User, ownerId, owner);
        AssertChanges(creations[0], """{"name":"ERP auditado","scopes":["documents:read"],"expires_at":null}""");
        AssertLog(revocations[0], "api_key.revoked", "api_key", keyId.ToString(), company.Id, ActorKind.User, ownerId, revoke);
        AssertChanges(revocations[0], """{"scopes":["documents:read"]}""");
        AssertLog(platformCreations[0], "api_key.created", "api_key", platformKeyId.ToString(), null, ActorKind.Platform, platform.ApiKeyId, platform);
        var stored = await QueryAsync(db => db.Set<ApiKey>().IgnoreQueryFilters().SingleAsync(row => row.Id == keyId));
        AssertNoSecret(creations[0], key.GetProperty("key").GetString()!, key.GetProperty("key_prefix").GetString()!, stored.KeyHash);
        AssertNoSecret(revocations[0], key.GetProperty("key").GetString()!, key.GetProperty("key_prefix").GetString()!, stored.KeyHash);
        Assert.Multiple(async () =>
        {
            Assert.That(refusedResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(againResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await LogsOfAsync(refused), Is.Empty);
            Assert.That(await LogsOfAsync(again), Is.Empty, "Revoking a revoked key changes nothing.");
        });
    }
}
