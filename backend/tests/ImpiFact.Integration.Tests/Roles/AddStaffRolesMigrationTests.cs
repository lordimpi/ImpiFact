using Dapper;
using ImpiFact.Application.Abstractions;
using ImpiFact.Domain.Identity;
using ImpiFact.Infrastructure;
using ImpiFact.Infrastructure.Persistence;
using ImpiFact.Infrastructure.Persistence.Seeding;
using ImpiFact.Infrastructure.Tenancy;
using ImpiFact.Integration.Tests.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ImpiFact.Integration.Tests.Roles;

/// <summary>
/// The <c>AddStaffRoles</c> migration (phase 7b, T6) only inserts the three staff roles with their fixed keys, on each
/// database engine; its Down only deletes them, and the existing roles and memberships are never touched. It runs on its
/// own server because it migrates down and up.
/// </summary>
[TestFixture]
[Category("Integration")]
public sealed class AddStaffRolesMigrationTests
{
    private const string Migration = "_AddStaffRoles";

    private static readonly (Guid Id, string Name)[] Before =
    [
        (PlatformSeed.PlatformAdminRoleId, RoleNames.PlatformAdmin),
        (PlatformSeed.ResellerRoleId, RoleNames.Reseller),
        (PlatformSeed.OwnerRoleId, RoleNames.Owner),
        (PlatformSeed.SellerRoleId, RoleNames.Seller),
        (PlatformSeed.CustomerRoleId, RoleNames.Customer),
    ];

    private static readonly (Guid Id, string Name)[] Added =
    [
        (PlatformSeed.AdminRoleId, RoleNames.Admin),
        (PlatformSeed.AccountantRoleId, RoleNames.Accountant),
        (PlatformSeed.BillingAssistantRoleId, RoleNames.BillingAssistant),
    ];

    [Test]
    public async Task Up_inserts_the_three_staff_roles_and_down_deletes_only_them()
    {
        await using var server = TestDatabase.CreateServer();
        await server.StartAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = TestDatabase.ProviderName,
                ["Database:ConnectionString"] = server.GetConnectionString(),
            })
            .Build();
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddInfrastructure(configuration, TestDatabase.Providers);
        await using var services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(null, userId: null, ActorType.System);
        var db = scope.ServiceProvider.GetRequiredService<ImpiFactDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var index = migrations.FindIndex(name => name.EndsWith(Migration, StringComparison.Ordinal));
        Assert.That(index, Is.GreaterThan(0), $"The {Migration} migration is missing in ImpiFact.Infrastructure.{TestDatabase.ProviderName}.");
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(migrations[index - 1]);
        await new CatalogSynchronizer(db).SynchronizeAsync(CancellationToken.None);

        var companyId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();
        db.Add(ModelGraph.NewCompany(companyId, "900765433"));
        db.Add(new User { Id = userId, Email = $"{userId:N}@example.com", PasswordHash = "x", Name = "Antes", SecurityStamp = "s" });
        db.Add(new UserCompany { UserId = userId, CompanyId = companyId, RoleId = PlatformSeed.SellerRoleId });
        await db.SaveChangesAsync();
        var beforeUp = await RolesAsync(server.GetConnectionString());

        await migrator.MigrateAsync();
        var afterUp = await RolesAsync(server.GetConnectionString());
        await migrator.MigrateAsync(migrations[index - 1]);
        var afterDown = await RolesAsync(server.GetConnectionString());
        await migrator.MigrateAsync();

        await using var connection = TestDatabase.Connect(server.GetConnectionString());
        var membership = await connection.QuerySingleAsync<Guid>("select role_id from user_companies where user_id = @userId", new { userId });
        Assert.Multiple(() =>
        {
            Assert.That(beforeUp, Is.EquivalentTo(Before));
            Assert.That(afterUp, Is.EquivalentTo(Before.Concat(Added)));
            Assert.That(afterDown, Is.EquivalentTo(Before), "Down deletes only the three staff roles.");
            Assert.That(membership, Is.EqualTo(PlatformSeed.SellerRoleId), "The memberships that existed are unchanged.");
        });
    }

    private static async Task<List<(Guid Id, string Name)>> RolesAsync(string connectionString)
    {
        await using var connection = TestDatabase.Connect(connectionString);
        return [.. await connection.QueryAsync<(Guid Id, string Name)>("select id, name from roles")];
    }
}
