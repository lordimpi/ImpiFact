using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;
using ImpiFact.Domain.Identity;
using ImpiFact.Infrastructure.Companies;
using ImpiFact.Infrastructure.Persistence;
using ImpiFact.Infrastructure.Persistence.Seeding;
using ImpiFact.Infrastructure.Platform.Scheduling;
using ImpiFact.Integration.Tests.Companies;
using ImpiFact.Integration.Tests.DianSend;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImpiFact.Integration.Tests.Backups;

/// <summary>Guards of the company backups (S6.1): concurrent requests, tenant isolation, scopes and cleanup scoping.</summary>
[TestFixture]
[Category("Integration")]
public sealed class BackupGuardTests
{
    private readonly BackupGate _gate = new();
    private TestDatabaseServer? _container;
    private CompanyApiFactory? _api;
    private HttpClient? _platform;

    private CompanyApiFactory Api => _api!;

    private HttpClient Platform => _platform!;

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        _container = TestDatabase.CreateServer();
        await _container.StartAsync();
        _api = new CompanyApiFactory(_container.GetConnectionString(), builder => builder.ConfigureTestServices(services =>
            services.AddScoped<ICompanyBackups>(sp => new GatedBackups(new EfCompanyBackups(sp.GetRequiredService<ImpiFactDbContext>()), _gate))));
        await using (var scope = _api.OpenScope(companyId: null, userId: null, ActorType.System))
        {
            await scope.Db.Database.MigrateAsync();
            await new CatalogSynchronizer(scope.Db).SynchronizeAsync(CancellationToken.None);
        }

        _platform = await _api.ClientWithNewKeyAsync(companyId: null, ApiScopes.Platform);
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        _platform?.Dispose();
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    /// <summary>
    /// S6.1 «Solo uno pendiente o en proceso a la vez»: request B has read «no active backup» when request A commits its
    /// pending backup; B must still be refused (409) and the company must keep a single active backup.
    /// </summary>
    [Test]
    public async Task Two_interleaved_requests_never_leave_two_active_backups()
    {
        var (companyId, _, client) = await CompanyAsync();
        using (var off = await client.PutAsJsonAsync("/api/v1/backups/schedule", new { frequency = "off" }))
        {
            Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK), await off.Content.ReadAsStringAsync());
        }

        _gate.Arm();
        var second = client.PostAsync("/api/v1/backups", null);
        await _gate.Paused.Task.WaitAsync(TimeSpan.FromSeconds(30));
        using var first = await client.PostAsync("/api/v1/backups", null);
        _gate.Release.SetResult();
        using var late = await second;

        var active = await QueryAsync(db => db.Set<CompanyBackup>().IgnoreQueryFilters().AsNoTracking()
            .CountAsync(row => row.CompanyId == companyId && (row.Status == BackupStatus.Pending || row.Status == BackupStatus.Processing)));
        Assert.Multiple(() =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
            Assert.That(late.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "The interleaved request must be refused.");
            Assert.That(active, Is.EqualTo(1), "Only one pending or processing backup per company.");
        });
    }

    /// <summary>S8 isolation: the platform route of company A never serves a backup of company B.</summary>
    [Test]
    public async Task The_platform_route_of_one_company_does_not_serve_the_backup_of_another()
    {
        var (_, nitA, clientA) = await CompanyAsync();
        var (companyB, _, _) = await CompanyAsync();
        var backupB = await ReadyBackupAsync(companyB, BackupKind.Manual, Api.Clock.UtcNow.AddDays(-1), Api.Clock.UtcNow.AddDays(6));

        using var viaPlatform = await Platform.GetAsync($"/api/v1/platform/companies/{nitA}/backups/{backupB}/download");
        using var viaCompany = await clientA.GetAsync($"/api/v1/backups/{backupB}/download");
        var list = await GetJsonAsync(Platform, $"/api/v1/platform/companies/{nitA}/backups");
        var code = await CodeAsync(viaPlatform);

        Assert.Multiple(() =>
        {
            Assert.That(viaPlatform.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(code, Is.EqualTo("backup.not_found"));
            Assert.That(viaCompany.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(list.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()), Has.No.Member(backupB));
        });
    }

    /// <summary>S6.1 «los pide y los descarga quien tenga config:write»: other company scopes get 403 on every company route.</summary>
    [TestCase(ApiScopes.DocumentsRead)]
    [TestCase(ApiScopes.DocumentsWrite)]
    [TestCase(ApiScopes.InvoicesWrite)]
    public async Task A_company_credential_without_config_write_gets_403_on_every_backup_route(string scope)
    {
        var (companyId, nit, _) = await CompanyAsync();
        var backup = await ReadyBackupAsync(companyId, BackupKind.Manual, Api.Clock.UtcNow.AddDays(-1), Api.Clock.UtcNow.AddDays(6));
        using var client = await Api.ClientWithNewKeyAsync(companyId, scope);
        using var companyWithPlatformScope = await Api.ClientWithNewKeyAsync(companyId, ApiScopes.Platform, ApiScopes.ConfigWrite);

        var statuses = new List<HttpStatusCode>();
        foreach (var request in new Func<HttpClient, Task<HttpResponseMessage>>[]
        {
            c => c.PostAsync("/api/v1/backups", null),
            c => c.GetAsync("/api/v1/backups"),
            c => c.GetAsync($"/api/v1/backups/{backup}/download"),
            c => c.GetAsync("/api/v1/backups/schedule"),
            c => c.PutAsJsonAsync("/api/v1/backups/schedule", new { frequency = "weekly" }),
        })
        {
            using var response = await request(client);
            statuses.Add(response.StatusCode);
        }

        using var platformList = await companyWithPlatformScope.GetAsync($"/api/v1/platform/companies/{nit}/backups");
        using var platformDownload = await companyWithPlatformScope.GetAsync($"/api/v1/platform/companies/{nit}/backups/{backup}/download");
        Assert.Multiple(() =>
        {
            Assert.That(statuses, Is.All.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(platformList.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(platformDownload.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(RoleScopes.For([RoleNames.Accountant], companyId), Has.No.Member(ApiScopes.ConfigWrite));
            Assert.That(RoleScopes.For([RoleNames.BillingAssistant], companyId), Has.No.Member(ApiScopes.ConfigWrite));
            Assert.That(RoleScopes.For([RoleNames.Admin], companyId), Has.Member(ApiScopes.ConfigWrite));
        });
    }

    /// <summary>
    /// S6.1 «Se guardan los últimos 4 respaldos programados» and «vence a los 7 días»: the cleanup expires only the fifth
    /// oldest scheduled backup and the expired manual one of company A, and touches nothing of company B.
    /// </summary>
    [Test]
    public async Task The_cleanup_deletes_only_the_old_scheduled_and_expired_manual_backups_of_each_company()
    {
        var (companyA, _, _) = await CompanyAsync();
        var (companyB, _, _) = await CompanyAsync();
        var now = Api.Clock.UtcNow;
        var scheduledA = new List<Guid>();
        for (var week = 5; week >= 1; week--)
        {
            scheduledA.Add(await ReadyBackupAsync(companyA, BackupKind.Scheduled, now.AddDays(-7 * week), expiresAt: null));
        }

        var expiredManualA = await ReadyBackupAsync(companyA, BackupKind.Manual, now.AddDays(-8), now.AddDays(-1));
        var liveManualA = await ReadyBackupAsync(companyA, BackupKind.Manual, now.AddDays(-1), now.AddDays(6));
        var scheduledB = await ReadyBackupAsync(companyB, BackupKind.Scheduled, now.AddDays(-70), expiresAt: null);
        var liveManualB = await ReadyBackupAsync(companyB, BackupKind.Manual, now.AddDays(-2), now.AddDays(5));

        await using (var worker = await DianSendHost.StartAsync(Api.SharedSettings, _container!.GetConnectionString()))
        {
            worker.Clock.Advance(Api.Clock.UtcNow - worker.Clock.UtcNow);
            var run = await worker.Services.GetRequiredService<ScheduledJobsService>().RunAsync("CompanyBackupCleanup", CancellationToken.None);
            Assert.That(run.Outcome, Is.EqualTo(ScheduledJobOutcome.Completed));
        }

        var rows = await QueryAsync(db => db.Set<CompanyBackup>().IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.CompanyId == companyA || row.CompanyId == companyB).ToDictionaryAsync(row => row.Id));
        var expired = rows.Values.Where(row => row.Status == BackupStatus.Expired).Select(row => row.Id).ToList();
        var oldGone = !await ExistsAsync($"{companyA:D}/backups/{scheduledA[0]:D}.zip");
        var keptA = await ExistsAsync($"{companyA:D}/backups/{scheduledA[1]:D}.zip");
        var keptB = await ExistsAsync($"{companyB:D}/backups/{scheduledB:D}.zip");
        Assert.Multiple(() =>
        {
            Assert.That(expired, Is.EquivalentTo(new[] { scheduledA[0], expiredManualA }));
            Assert.That(rows[scheduledA[0]].StorageKey, Is.Null);
            Assert.That(rows[scheduledB].Status, Is.EqualTo(BackupStatus.Ready));
            Assert.That(rows[liveManualA].Status, Is.EqualTo(BackupStatus.Ready));
            Assert.That(rows[liveManualB].Status, Is.EqualTo(BackupStatus.Ready));
            Assert.That(oldGone, Is.True);
            Assert.That(keptA, Is.True);
            Assert.That(keptB, Is.True);
        });
    }

    private async Task<(Guid Id, string Nit, HttpClient Client)> CompanyAsync()
    {
        var (nit, dv) = CompaniesHost.NewNit();
        using var response = await Platform.PostAsJsonAsync($"/api/v1/companies/{nit}/{dv}", CompanyApiTests.CompanyBody(nit, $"PROBE {nit}"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        using var json = JsonDocument.Parse(body);
        return (json.RootElement.GetProperty("company").GetProperty("id").GetGuid(), nit, Api.ClientWith(json.RootElement.GetProperty("token").GetString()!));
    }

    private async Task<Guid> ReadyBackupAsync(Guid companyId, BackupKind kind, DateTimeOffset completedAt, DateTimeOffset? expiresAt)
    {
        var id = Guid.CreateVersion7();
        var key = $"{companyId:D}/backups/{id:D}.zip";
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        using (var content = new MemoryStream([0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]))
        {
            await scope.Services.GetRequiredService<IBlobStorage>().PutAsync(key, content, "application/zip", CancellationToken.None);
        }

        scope.Db.Add(new CompanyBackup
        {
            Id = id, CompanyId = companyId, Status = BackupStatus.Ready, Kind = kind, RequestedByType = ActorKind.System,
            CompletedAt = completedAt, ExpiresAt = expiresAt, StorageKey = key, SizeBytes = 22,
        });
        await scope.Db.SaveChangesAsync();
        return id;
    }

    private async Task<bool> ExistsAsync(string key)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        try
        {
            await using var stream = await scope.Services.GetRequiredService<IBlobStorage>().OpenReadAsync(key, CancellationToken.None);
            return true;
        }
        catch (BlobNotFoundException)
        {
            return false;
        }
    }

    private async Task<T> QueryAsync<T>(Func<ImpiFactDbContext, Task<T>> query)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        return await query(scope.Db);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();

    /// <summary>Pauses the first armed request right after it read «no active backup», until the test releases it.</summary>
    private sealed class BackupGate
    {
        private int _armed;

        public TaskCompletionSource Paused { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm()
        {
            Paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _armed, 1);
        }

        public async Task PauseIfArmedAsync()
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Paused.SetResult();
                await Release.Task;
            }
        }
    }

    private sealed class GatedBackups(ICompanyBackups inner, BackupGate gate) : ICompanyBackups
    {
        public Task<CompanyBackup?> FindAsync(Guid companyId, Guid backupId, CancellationToken ct) => inner.FindAsync(companyId, backupId, ct);

        public async Task<bool> HasActiveAsync(Guid companyId, CancellationToken ct)
        {
            var active = await inner.HasActiveAsync(companyId, ct);
            await gate.PauseIfArmedAsync();
            return active;
        }

        public Task<IReadOnlyList<CompanyBackup>> ListRecentAsync(Guid companyId, int limit, CancellationToken ct) => inner.ListRecentAsync(companyId, limit, ct);

        public Task<CompanyBackupSchedule?> GetScheduleAsync(Guid companyId, CancellationToken ct) => inner.GetScheduleAsync(companyId, ct);

        public Task<IReadOnlyList<CompanyBackupSchedule>> ListDueSchedulesAsync(DateTimeOffset now, int limit, CancellationToken ct) =>
            inner.ListDueSchedulesAsync(now, limit, ct);

        public Task<IReadOnlyList<CompanyBackup>> ListReadyAsync(CancellationToken ct) => inner.ListReadyAsync(ct);

        public void Add<TEntity>(TEntity entity)
            where TEntity : class => inner.Add(entity);

        public void MarkRequested(CompanyBackupSchedule schedule) => inner.MarkRequested(schedule);

        public void Discard() => inner.Discard();
    }
}
