using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;
using ImpiFact.Domain.Documents;
using ImpiFact.Domain.Identity;
using ImpiFact.Domain.Masters;
using ImpiFact.Domain.Platform;
using ImpiFact.Infrastructure.Persistence.Seeding;
using ImpiFact.Infrastructure.Platform.Scheduling;
using ImpiFact.Integration.Tests.Companies;
using ImpiFact.Integration.Tests.DianSend;
using ImpiFact.Integration.Tests.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImpiFact.Integration.Tests.Backups;

/// <summary>
/// Company backups (phase 7b, T7, S6, S6.1) on their own database, through the real endpoints and the real Worker
/// composition: a request is built by the outbox processor, listed as ready and downloaded as a ZIP with the company's
/// documents and data and none of its secrets; the audit rows are written; another company's backup is 404; a second pending
/// one is 409; an expired one is not downloadable and the cleanup deletes its file; the platform routes work for any company
/// and refuse company credentials; the schedule creates a scheduled backup when due.
/// </summary>
[TestFixture]
[Category("Integration")]
public sealed class CompanyBackupApiTests
{
    private TestDatabaseServer? _container;
    private CompanyApiFactory? _api;
    private HttpClient? _platform;

    private CompanyApiFactory Api => _api ?? throw new InvalidOperationException("The backup API host is not running.");

    private HttpClient Platform => _platform ?? throw new InvalidOperationException("The platform client is missing.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        _container = TestDatabase.CreateServer();
        await _container.StartAsync();
        _api = new CompanyApiFactory(_container.GetConnectionString());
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

    [Test]
    public async Task A_backup_is_built_by_the_worker_listed_as_ready_and_downloaded_with_the_data_and_no_secret()
    {
        var company = await CompanyAsync();
        var seeded = await SeedAsync(company);
        await using var worker = await WorkerAsync();

        using var requested = await company.Client.PostAsync("/api/v1/backups", null);
        var requestedBody = await requested.Content.ReadAsStringAsync();
        Assert.That(requested.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), requestedBody);
        var backupId = JsonDocument.Parse(requestedBody).RootElement.GetProperty("id").GetGuid();
        using (var again = await company.Client.PostAsync("/api/v1/backups", null))
        {
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await CodeAsync(again), Is.EqualTo("backup.already_pending"));
        }

        Assert.That(await worker.Processor.ProcessBatchAsync(CancellationToken.None), Is.GreaterThanOrEqualTo(1));

        var list = await GetJsonAsync(company.Client, "/api/v1/backups");
        var item = list.GetProperty("items")[0];
        Assert.Multiple(() =>
        {
            Assert.That(item.GetProperty("id").GetGuid(), Is.EqualTo(backupId));
            Assert.That(item.GetProperty("status").GetString(), Is.EqualTo("ready"));
            Assert.That(item.GetProperty("kind").GetString(), Is.EqualTo("manual"));
            Assert.That(item.GetProperty("requested_by").GetString(), Is.EqualTo("api_key"));
            Assert.That(item.GetProperty("size_bytes").GetInt64(), Is.GreaterThan(0));
            Assert.That(item.GetProperty("expires_at").GetDateTimeOffset(), Is.EqualTo(Api.Clock.UtcNow.AddDays(7)));
            Assert.That(list.GetProperty("has_active").GetBoolean(), Is.False);
        });

        using var download = await company.Client.GetAsync($"/api/v1/backups/{backupId}/download");
        Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK), await download.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(download.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/zip"));
            Assert.That(download.Content.Headers.ContentDisposition?.FileName?.Trim('"'), Is.EqualTo($"respaldo-{company.Nit}-20260115.zip"));
        });
        var entries = await EntriesAsync(download);

        var folder = $"documents/SETP{seeded.DocumentNumber}_{seeded.DocumentId:N}";
        Assert.Multiple(() =>
        {
            Assert.That(entries.Keys, Is.SupersetOf(new[]
            {
                "manifest.json", "data/company.json", "data/customers.json", "data/products.json", "data/resolutions.json",
                "data/documents.json", "data/received_documents.json", "data/radian_events.json", $"{folder}/signed.xml", $"{folder}/document.pdf",
            }));
            Assert.That(entries.Keys.Where(path => path.EndsWith(".zip", StringComparison.Ordinal)), Is.Empty, "The ZIP sent to the DIAN stays out.");
            Assert.That(Encoding.UTF8.GetString(entries[$"{folder}/signed.xml"]), Is.EqualTo(seeded.SignedXml));
            Assert.That(Text(entries, "data/company.json"), Does.Contain(company.Nit));
            Assert.That(Text(entries, "data/customers.json"), Does.Contain("CLIENTE DEL RESPALDO"));
            Assert.That(Text(entries, "data/products.json"), Does.Contain("PRODUCTO-RESPALDO"));
            Assert.That(Text(entries, "data/resolutions.json"), Does.Contain("18760000001"));
            Assert.That(Text(entries, "data/documents.json"), Does.Contain($"SETP{seeded.DocumentNumber}"));
            Assert.That(Text(entries, "data/company.json"), Does.Contain("smtp.respaldo.test"), "The mail server without its credentials.");
        });
        using var manifest = JsonDocument.Parse(entries["manifest.json"]);
        Assert.That(manifest.RootElement.GetProperty("counts").GetProperty("documents").GetInt32(), Is.EqualTo(1));

        var leaks = seeded.Secrets
            .SelectMany(secret => entries.Where(entry => Contains(entry.Value, secret)).Select(entry => $"{entry.Key} has {secret}"))
            .ToList();
        Assert.That(leaks, Is.Empty);

        var audit = await QueryAsync(db => db.Set<AuditLog>().AsNoTracking()
            .Where(row => row.EntityId == backupId.ToString()).OrderBy(row => row.Id).Select(row => row.Action).ToListAsync());
        var notices = await QueryAsync(db => db.Set<Notification>().IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.CompanyId == company.Id).Select(row => row.Type).ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(audit, Is.EqualTo(new[] { AuditActions.CompanyBackupRequested, AuditActions.CompanyBackupDownloaded }));
            Assert.That(notices, Does.Contain("BackupReady"));
        });
    }

    [Test]
    public async Task The_backup_of_another_company_is_not_found()
    {
        var owner = await CompanyAsync();
        var other = await CompanyAsync();
        var backup = await ReadyBackupAsync(owner.Id, expiresAt: Api.Clock.UtcNow.AddDays(1));

        using var response = await other.Client.GetAsync($"/api/v1/backups/{backup}/download");
        var code = await CodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(code, Is.EqualTo("backup.not_found"));
        });
        var list = await GetJsonAsync(other.Client, "/api/v1/backups");
        Assert.That(list.GetProperty("items").GetArrayLength(), Is.Zero);
    }

    [Test]
    public async Task An_expired_backup_cannot_be_downloaded_and_the_cleanup_deletes_its_file()
    {
        var company = await CompanyAsync();
        var backup = await ReadyBackupAsync(company.Id, expiresAt: Api.Clock.UtcNow.AddHours(-1));
        var key = $"{company.Id:D}/backups/{backup:D}.zip";

        using (var response = await company.Client.GetAsync($"/api/v1/backups/{backup}/download"))
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await CodeAsync(response), Is.EqualTo("backup.expired"));
        }

        Assert.That((await GetJsonAsync(company.Client, "/api/v1/backups")).GetProperty("items")[0].GetProperty("status").GetString(), Is.EqualTo("expired"));

        await using var worker = await WorkerAsync();
        var run = await worker.Services.GetRequiredService<ScheduledJobsService>().RunAsync("CompanyBackupCleanup", CancellationToken.None);

        var row = await QueryAsync(db => db.Set<CompanyBackup>().IgnoreQueryFilters().AsNoTracking().SingleAsync(item => item.Id == backup));
        Assert.Multiple(() =>
        {
            Assert.That(run.Outcome, Is.EqualTo(ScheduledJobOutcome.Completed));
            Assert.That(row.Status, Is.EqualTo(BackupStatus.Expired));
            Assert.That(row.StorageKey, Is.Null);
            Assert.That(async () => await OpenAsync(key), Throws.InstanceOf<BlobNotFoundException>());
        });
    }

    [Test]
    public async Task The_platform_requests_lists_and_downloads_the_backup_of_any_company_and_company_credentials_get_403()
    {
        var company = await CompanyAsync();
        await using var worker = await WorkerAsync();

        using var requested = await Platform.PostAsync($"/api/v1/platform/companies/{company.Nit}/backups", null);
        var body = await requested.Content.ReadAsStringAsync();
        Assert.That(requested.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), body);
        var backupId = JsonDocument.Parse(body).RootElement.GetProperty("id").GetGuid();
        await worker.Processor.ProcessBatchAsync(CancellationToken.None);

        var list = await GetJsonAsync(Platform, $"/api/v1/platform/companies/{company.Nit}/backups");
        using var download = await Platform.GetAsync($"/api/v1/platform/companies/{company.Nit}/backups/{backupId}/download");
        var entries = await EntriesAsync(download);
        using var forbidden = await company.Client.PostAsync($"/api/v1/platform/companies/{company.Nit}/backups", null);
        using var forbiddenList = await company.Client.GetAsync($"/api/v1/platform/companies/{company.Nit}/backups");
        using var platformOnCompanyRoute = await Platform.GetAsync("/api/v1/backups");
        using var unknown = await Platform.PostAsync("/api/v1/platform/companies/999999999/backups", null);

        Assert.Multiple(() =>
        {
            Assert.That(list.GetProperty("items")[0].GetProperty("status").GetString(), Is.EqualTo("ready"));
            Assert.That(list.GetProperty("items")[0].GetProperty("requested_by").GetString(), Is.EqualTo("platform"));
            Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(entries.ContainsKey("manifest.json"), Is.True);
            Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(forbiddenList.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(platformOnCompanyRoute.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
        var audit = await QueryAsync(db => db.Set<AuditLog>().AsNoTracking()
            .Where(row => row.EntityId == backupId.ToString()).OrderBy(row => row.Id).ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(audit.Select(row => row.Action), Is.EqualTo(new[] { AuditActions.CompanyBackupRequested, AuditActions.CompanyBackupDownloaded }));
            Assert.That(audit.Select(row => row.ActorType), Is.All.EqualTo(ActorKind.Platform));
            Assert.That(audit.Select(row => row.CompanyId), Is.All.EqualTo(company.Id));
        });
    }

    [Test]
    public async Task A_weekly_schedule_creates_a_scheduled_backup_when_due_and_moves_the_next_run()
    {
        var company = await CompanyAsync();

        using var saved = await company.Client.PutAsJsonAsync("/api/v1/backups/schedule", new { frequency = "weekly" });
        var body = await saved.Content.ReadAsStringAsync();
        Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        var firstRun = new DateTimeOffset(2026, 1, 16, 5, 0, 0, TimeSpan.Zero);
        Assert.That(JsonDocument.Parse(body).RootElement.GetProperty("next_run_at").GetDateTimeOffset(), Is.EqualTo(firstRun));
        using (var invalid = await company.Client.PutAsJsonAsync("/api/v1/backups/schedule", new { frequency = "daily" }))
        {
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
        }

        await using var worker = await WorkerAsync();
        worker.Clock.Advance(firstRun.AddHours(3) - worker.Clock.UtcNow);
        await worker.Services.GetRequiredService<ScheduledJobsService>().RunAsync("CompanyBackupScheduler", CancellationToken.None);
        await worker.Processor.ProcessBatchAsync(CancellationToken.None);

        var backups = await QueryAsync(db => db.Set<CompanyBackup>().IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.CompanyId == company.Id).ToListAsync());
        var schedule = await GetJsonAsync(company.Client, "/api/v1/backups/schedule");
        Assert.Multiple(() =>
        {
            Assert.That(backups, Has.Count.EqualTo(1));
            Assert.That(backups[0].Kind, Is.EqualTo(BackupKind.Scheduled));
            Assert.That(backups[0].Status, Is.EqualTo(BackupStatus.Ready));
            Assert.That(backups[0].ExpiresAt, Is.Null);
            Assert.That(backups[0].RequestedByType, Is.EqualTo(ActorKind.System));
            Assert.That(schedule.GetProperty("frequency").GetString(), Is.EqualTo("weekly"));
            Assert.That(schedule.GetProperty("next_run_at").GetDateTimeOffset(), Is.EqualTo(firstRun.AddDays(7)));
        });
    }

    private sealed record TestCompany(Guid Id, string Nit, HttpClient Client, string Token);

    private sealed record Seeded(Guid DocumentId, long DocumentNumber, string SignedXml, IReadOnlyList<string> Secrets);

    /// <summary>A company created by the platform, with the client of the API key the creation returns.</summary>
    private async Task<TestCompany> CompanyAsync()
    {
        var (nit, dv) = CompaniesHost.NewNit();
        using var response = await Platform.PostAsJsonAsync($"/api/v1/companies/{nit}/{dv}", CompanyApiTests.CompanyBody(nit, $"RESPALDO {nit}"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        using var json = JsonDocument.Parse(body);
        var token = json.RootElement.GetProperty("token").GetString()!;
        return new TestCompany(json.RootElement.GetProperty("company").GetProperty("id").GetGuid(), nit, Api.ClientWith(token), token);
    }

    /// <summary>
    /// The data the ZIP must carry (a customer, a product, a resolution and an accepted document with its files) and every
    /// secret it must not: the software id, the PIN cipher and the test set id, the certificate reference, the technical
    /// key, the mail user and password cipher, the API key and its hash, and a user's password and its hash.
    /// </summary>
    private async Task<Seeded> SeedAsync(TestCompany company)
    {
        var marker = Guid.NewGuid().ToString("N");
        var secrets = new List<string>
        {
            "SWID" + marker, "PINCIPHER" + marker, "TESTSET" + marker, "CERTREF" + marker, "TECHKEY" + marker, "SMTPUSER" + marker,
            "SMTPCIPHER" + marker, company.Token,
        };
        const string password = "Clave-Del-Usuario-Respaldo-1";
        using (var user = await Platform.PostAsJsonAsync(
            "/api/v1/users", new { email = $"respaldo-{marker}@example.com", password, name = "Usuaria Respaldo", role = RoleNames.Owner, company_id = company.Id }))
        {
            Assert.That(user.StatusCode, Is.EqualTo(HttpStatusCode.Created), await user.Content.ReadAsStringAsync());
        }

        secrets.Add(password);
        var number = 990000000L + Random.Shared.Next(1, 4_000_000);
        var signedXml = $"<Invoice><ID>SETP{number}</ID></Invoice>";
        var document = ModelGraph.NewDocument(company.Id, number, cufe: "cufe" + marker);
        await using (var scope = Api.OpenScope(null, null, ActorType.System))
        {
            var db = scope.Db;
            secrets.Add(await db.Set<ApiKey>().Where(row => row.CompanyId == company.Id).Select(row => row.KeyHash).SingleAsync());
            secrets.Add(await db.Set<User>().Where(row => row.Email == $"respaldo-{marker}@example.com").Select(row => row.PasswordHash).SingleAsync());

            db.Add(new CompanySoftware
            {
                CompanyId = company.Id, DocumentKind = DocumentKind.SupportDocument, TypeEnvironmentId = 2,
                SoftwareIdentifier = "SWID" + marker, PinCipher = "PINCIPHER" + marker, DianUrl = DianSendHost.HabilitationUrl,
                TestSetId = "TESTSET" + marker,
            });
            db.Add(new Certificate
            {
                CompanyId = company.Id, Name = "firma.p12", SecretRef = "CERTREF" + marker, Thumbprint = "AB12", Subject = "CN=RESPALDO",
                Issuer = "CN=CA", NotBefore = Api.Clock.UtcNow.AddYears(-1), NotAfter = Api.Clock.UtcNow.AddYears(1), IsActive = true,
            });
            db.Add(new Resolution
            {
                CompanyId = company.Id, DocumentTypeId = 1, TypeEnvironmentId = 2, Prefix = "SETP", ResolutionNumber = "18760000001",
                TechnicalKey = "TECHKEY" + marker, RangeFrom = 990000000, RangeTo = 995000000, IsActive = true,
            });
            db.Add(new CompanyMailSettings
            {
                CompanyId = company.Id, Host = "smtp.respaldo.test", Port = 587, Username = "SMTPUSER" + marker,
                PasswordCipher = "SMTPCIPHER" + marker, Encryption = "tls", FromAddress = "facturas@respaldo.test",
            });
            db.Add(new Customer
            {
                CompanyId = company.Id, IdentificationNumber = "900765432", TypeDocumentIdentificationId = 6, Name = "CLIENTE DEL RESPALDO",
            });
            db.Add(new Item { CompanyId = company.Id, Code = "PRODUCTO-RESPALDO", Name = "Producto del respaldo", UnitMeasureId = 70, TypeItemIdentificationId = 4 });
            db.Add(document);
            await db.SaveChangesAsync();

            var storage = scope.Services.GetRequiredService<IBlobStorage>();
            await AddFileAsync(db, storage, document, DocumentFileKind.SignedXml, Encoding.UTF8.GetBytes(signedXml));
            await AddFileAsync(db, storage, document, DocumentFileKind.Pdf, [0x25, 0x50, 0x44, 0x46]);
            await AddFileAsync(db, storage, document, DocumentFileKind.SentZip, [0x50, 0x4B, 0x03, 0x04]);
            await db.SaveChangesAsync();
        }

        return new Seeded(document.Id, number, signedXml, secrets);
    }

    private static async Task AddFileAsync(
        Infrastructure.Persistence.ImpiFactDbContext db, IBlobStorage storage, Document document, DocumentFileKind kind, byte[] content)
    {
        var key = $"{document.CompanyId:N}/documents/{document.Id:N}/{kind}";
        using (var stream = new MemoryStream(content))
        {
            await storage.PutAsync(key, stream, "application/octet-stream", CancellationToken.None);
        }

        db.Add(new DocumentFile
        {
            CompanyId = document.CompanyId, DocumentId = document.Id, Kind = kind, StorageProvider = StorageProvider.Local,
            StorageKey = key, ContentType = "application/octet-stream", SizeBytes = content.Length,
            Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)),
        });
    }

    /// <summary>A ready manual backup written straight to the database, with a small file in the storage.</summary>
    private async Task<Guid> ReadyBackupAsync(Guid companyId, DateTimeOffset expiresAt)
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
            Id = id, CompanyId = companyId, Status = BackupStatus.Ready, Kind = BackupKind.Manual, RequestedByType = ActorKind.ApiKey,
            CompletedAt = expiresAt.AddDays(-7), ExpiresAt = expiresAt, StorageKey = key, SizeBytes = 22,
        });
        await scope.Db.SaveChangesAsync();
        return id;
    }

    private async Task<Stream> OpenAsync(string key)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        return await scope.Services.GetRequiredService<IBlobStorage>().OpenReadAsync(key, CancellationToken.None);
    }

    /// <summary>A Worker on the API database and files, with its clock on the API time.</summary>
    private async Task<DianSendHost> WorkerAsync()
    {
        var worker = await DianSendHost.StartAsync(Api.SharedSettings, _container!.GetConnectionString());
        worker.Clock.Advance(Api.Clock.UtcNow - worker.Clock.UtcNow);
        return worker;
    }

    private async Task<T> QueryAsync<T>(Func<Infrastructure.Persistence.ImpiFactDbContext, Task<T>> query)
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

    private static async Task<Dictionary<string, byte[]>> EntriesAsync(HttpResponseMessage response)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            await using var stream = entry.Open();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            entries.Add(entry.FullName, copy.ToArray());
        }

        return entries;
    }

    private static string Text(Dictionary<string, byte[]> entries, string path) => Encoding.UTF8.GetString(entries[path]);

    private static bool Contains(byte[] content, string secret) =>
        content.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)) >= 0;
}
