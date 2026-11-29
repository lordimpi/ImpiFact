using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImpiFact.Domain.Identity;
using ImpiFact.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using static ImpiFact.Integration.Tests.Roles.StaffCompany;

namespace ImpiFact.Integration.Tests.Roles;

/// <summary>
/// Users of a company with the staff roles of phase 7b (T6, S5.1), through the real endpoints: the administrator
/// configures the company and manages its users but never manages owners nor changes its own role; every staff role is
/// listed, created and changed as itself (never flattened to seller), and the audit trail records the new role names.
/// </summary>
[TestFixture]
[Category("Integration")]
public sealed class StaffRoleUserTests
{
    [Test]
    public async Task An_admin_configures_creates_a_seller_and_changes_a_seller_to_accountant()
    {
        using var company = await StaffCompany.CreateAsync();
        using var admin = await company.SessionAsync(RoleNames.Admin);
        var sellerEmail = $"vendedor-{Guid.NewGuid():N}@example.com";

        using var software = await admin.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/software", new { id = DocumentIssue.IssuerSetup.SoftwareId, pin = DocumentIssue.IssuerSetup.SoftwarePin });
        using var created = await admin.PostAsJsonAsync("/api/v1/users", new { email = sellerEmail, password = Password, name = "Vendedor", role = "seller" });
        var sellerId = (await ReadAsync(created)).GetProperty("id").GetGuid();
        using var changed = await admin.PatchAsJsonAsync($"/api/v1/companies/{company.Nit}/users/{sellerId}", new { role = "accountant" });
        using var key = await admin.PostAsJsonAsync("/api/v1/api-keys", new { name = "ERP", scopes = new[] { "invoices:write" } });
        using var list = await admin.GetAsync($"/api/v1/companies/{company.Nit}/users");
        var items = Items(await list.Content.ReadAsStringAsync());

        Assert.Multiple(async () =>
        {
            Assert.That(software.StatusCode, Is.EqualTo(HttpStatusCode.OK), await software.Content.ReadAsStringAsync());
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created), await created.Content.ReadAsStringAsync());
            Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await changed.Content.ReadAsStringAsync());
            Assert.That((await ReadAsync(changed)).GetProperty("role").GetString(), Is.EqualTo("accountant"));
            Assert.That(key.StatusCode, Is.EqualTo(HttpStatusCode.Created), await key.Content.ReadAsStringAsync());
            Assert.That(items.Single(item => item.GetProperty("id").GetGuid() == sellerId).GetProperty("role").GetString(), Is.EqualTo("accountant"));
            Assert.That(await RoleIdsAsync(company.CompanyId, sellerId), Is.EqualTo(new[] { StaffRoleIds.Of(RoleNames.Accountant) }));
            Assert.That(await AuditRoleAsync(company.CompanyId, sellerId), Is.EqualTo("accountant"), "user.role_changed records the new role name.");
        });
    }

    [Test]
    public async Task An_admin_never_creates_changes_deactivates_or_promotes_an_owner_nor_changes_its_own_role()
    {
        using var company = await StaffCompany.CreateAsync();
        var owner = await company.AddUserAsync(RoleNames.Owner);
        var seller = await company.AddUserAsync(RoleNames.Seller);
        var adminUser = await company.AddUserAsync(RoleNames.Admin);
        using var admin = await company.SessionAsync(adminUser);
        var users = $"/api/v1/companies/{company.Nit}/users";

        using var createOwner = await admin.PostAsJsonAsync(
            "/api/v1/users", new { email = $"socio-{Guid.NewGuid():N}@example.com", password = Password, name = "Socio", role = "owner" });
        using var demoteOwner = await admin.PatchAsJsonAsync($"{users}/{owner.Id}", new { role = "seller" });
        using var deactivateOwner = await admin.PatchAsJsonAsync($"{users}/{owner.Id}", new { is_active = false });
        using var promoteSeller = await admin.PatchAsJsonAsync($"{users}/{seller.Id}", new { role = "owner" });
        using var ownRole = await admin.PatchAsJsonAsync($"{users}/{adminUser.Id}", new { role = "seller" });

        Assert.Multiple(async () =>
        {
            Assert.That((createOwner.StatusCode, await CodeAsync(createOwner)), Is.EqualTo((HttpStatusCode.Forbidden, "user.role_not_allowed")));
            Assert.That((demoteOwner.StatusCode, await CodeAsync(demoteOwner)), Is.EqualTo((HttpStatusCode.Forbidden, "user.owner_only")));
            Assert.That((deactivateOwner.StatusCode, await CodeAsync(deactivateOwner)), Is.EqualTo((HttpStatusCode.Forbidden, "user.owner_only")));
            Assert.That((promoteSeller.StatusCode, await CodeAsync(promoteSeller)), Is.EqualTo((HttpStatusCode.Forbidden, "user.owner_only")));
            Assert.That((ownRole.StatusCode, await CodeAsync(ownRole)), Is.EqualTo((HttpStatusCode.UnprocessableEntity, "user.cannot_change_own_role")));
            Assert.That(await RoleIdsAsync(company.CompanyId, owner.Id), Is.EqualTo(new[] { StaffRoleIds.Of(RoleNames.Owner) }), "The owner is unchanged.");
            Assert.That(await IsActiveAsync(company.CompanyId, owner.Id), Is.True);
            Assert.That(await RoleIdsAsync(company.CompanyId, seller.Id), Is.EqualTo(new[] { StaffRoleIds.Of(RoleNames.Seller) }));
            Assert.That(await RoleIdsAsync(company.CompanyId, adminUser.Id), Is.EqualTo(new[] { StaffRoleIds.Of(RoleNames.Admin) }));
        });
    }

    [Test]
    public async Task An_owner_still_gives_and_removes_the_owner_role_with_the_new_roles()
    {
        using var company = await StaffCompany.CreateAsync();
        var ownerUser = await company.AddUserAsync(RoleNames.Owner);
        var accountant = await company.AddUserAsync(RoleNames.Accountant);
        using var owner = await company.SessionAsync(ownerUser);
        var users = $"/api/v1/companies/{company.Nit}/users";

        using var promote = await owner.PatchAsJsonAsync($"{users}/{accountant.Id}", new { role = "owner" });
        using var demote = await owner.PatchAsJsonAsync($"{users}/{accountant.Id}", new { role = "admin" });
        using var invalid = await owner.PatchAsJsonAsync($"{users}/{accountant.Id}", new { role = "customer" });

        Assert.Multiple(async () =>
        {
            Assert.That(promote.StatusCode, Is.EqualTo(HttpStatusCode.OK), await promote.Content.ReadAsStringAsync());
            Assert.That(demote.StatusCode, Is.EqualTo(HttpStatusCode.OK), await demote.Content.ReadAsStringAsync());
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await RoleIdsAsync(company.CompanyId, accountant.Id), Is.EqualTo(new[] { StaffRoleIds.Of(RoleNames.Admin) }));
        });
    }

    [Test]
    public async Task Every_staff_role_is_listed_as_itself_and_the_customer_is_not_staff()
    {
        using var company = await StaffCompany.CreateAsync();
        var roles = new[] { RoleNames.Owner, RoleNames.Admin, RoleNames.Seller, RoleNames.Accountant, RoleNames.BillingAssistant };
        var created = new Dictionary<Guid, string>();
        foreach (var role in roles)
        {
            created[(await company.AddUserAsync(role)).Id] = role;
        }

        var customer = await company.AddCustomerAsync();
        using var list = await company.Platform.GetAsync($"/api/v1/companies/{company.Nit}/users");
        var items = Items(await list.Content.ReadAsStringAsync());

        Assert.Multiple(() =>
        {
            Assert.That(list.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(items.ToDictionary(item => item.GetProperty("id").GetGuid(), item => item.GetProperty("role").GetString()), Is.EquivalentTo(created));
            Assert.That(items.Select(item => item.GetProperty("id").GetGuid()), Does.Not.Contain(customer.Id));
        });
    }

    [Test]
    public async Task Deactivating_a_billing_assistant_keeps_its_role_and_the_audit_records_it()
    {
        using var company = await StaffCompany.CreateAsync();
        var assistant = await company.AddUserAsync(RoleNames.BillingAssistant);
        using var admin = await company.SessionAsync(RoleNames.Admin);

        using var deactivated = await admin.PatchAsJsonAsync($"/api/v1/companies/{company.Nit}/users/{assistant.Id}", new { is_active = false });

        Assert.Multiple(async () =>
        {
            Assert.That(deactivated.StatusCode, Is.EqualTo(HttpStatusCode.OK), await deactivated.Content.ReadAsStringAsync());
            Assert.That((await ReadAsync(deactivated)).GetProperty("role").GetString(), Is.EqualTo("billing_assistant"));
            Assert.That(await RoleIdsAsync(company.CompanyId, assistant.Id), Is.EqualTo(new[] { StaffRoleIds.Of(RoleNames.BillingAssistant) }));
            Assert.That(await IsActiveAsync(company.CompanyId, assistant.Id), Is.False);
            Assert.That(await CreatedRoleAsync(company.CompanyId, assistant.Id), Is.EqualTo("billing_assistant"), "user.created records the new role name.");
        });
    }

    private static List<JsonElement> Items(string text)
    {
        using var document = JsonDocument.Parse(text.Length == 0 ? "{}" : text);
        return document.RootElement.TryGetProperty("items", out var items) ? [.. items.EnumerateArray().Select(item => item.Clone())] : [];
    }

    private static async Task<Guid[]> RoleIdsAsync(Guid companyId, Guid userId)
    {
        await using var scope = StaffRolesHost.Api.OpenScope(null, null, Application.Abstractions.ActorType.System);
        return await scope.Db.Set<UserCompany>().IgnoreQueryFilters()
            .Where(link => link.CompanyId == companyId && link.UserId == userId)
            .Select(link => link.RoleId)
            .ToArrayAsync();
    }

    private static async Task<bool> IsActiveAsync(Guid companyId, Guid userId)
    {
        await using var scope = StaffRolesHost.Api.OpenScope(null, null, Application.Abstractions.ActorType.System);
        return await scope.Db.Set<UserCompany>().IgnoreQueryFilters()
            .Where(link => link.CompanyId == companyId && link.UserId == userId)
            .AllAsync(link => link.IsActive);
    }

    private static Task<string?> AuditRoleAsync(Guid companyId, Guid userId) => AuditFieldAsync(companyId, userId, "user.role_changed");

    private static Task<string?> CreatedRoleAsync(Guid companyId, Guid userId) => AuditFieldAsync(companyId, userId, "user.created");

    private static async Task<string?> AuditFieldAsync(Guid companyId, Guid userId, string action)
    {
        await using var scope = StaffRolesHost.Api.OpenScope(null, null, Application.Abstractions.ActorType.System);
        var entityId = userId.ToString();
        var row = await scope.Db.Set<AuditLog>().IgnoreQueryFilters()
            .SingleAsync(entry => entry.CompanyId == companyId && entry.EntityId == entityId && entry.Action == action);
        return row.Changes?["role"]?.GetValue<string>();
    }
}
