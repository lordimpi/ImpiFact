using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Application.Features.Companies.Backups;
using ImpiFact.Application.Tests.Auditing;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;
using Microsoft.Extensions.Logging.Abstractions;

namespace ImpiFact.Application.Tests.Features.Companies;

/// <summary>
/// Company backups (phase 7b, T7, S6.1): the ZIP layout and manifest, no secret in the JSON, the schedule and retention
/// rules, one pending backup per company, the downloads, the Worker handler and the two daily jobs.
/// </summary>
public sealed class CompanyBackupTests
{
    /// <summary>Monday 2-mar-2026 at 13:00 UTC, 08:00 in Colombia.</summary>
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 13, 0, 0, TimeSpan.Zero);

    private static readonly Guid CompanyId = Guid.CreateVersion7();

    private static readonly string[] SecretFragments =
        ["pin", "password", "secret", "cipher", "token", "hash", "key", "software_id", "software_identifier", "test_set", "username", "thumbprint"];

    private FakeCompanyBackups _backups = null!;
    private FakeBackupOutbox _outbox = null!;
    private FakeAuditTrail _audit = null!;
    private FakeBlobStorage _storage = null!;
    private FakeCompanyNotifications _notices = null!;
    private FakeClock _clock = null!;
    private FakeBackupSource _source = null!;

    /// <summary>NUnit reuses the fixture instance, so every test starts from fresh fakes.</summary>
    [SetUp]
    public void SetUp()
    {
        _backups = new FakeCompanyBackups();
        _outbox = new FakeBackupOutbox();
        _audit = new FakeAuditTrail();
        _storage = new FakeBlobStorage();
        _notices = new FakeCompanyNotifications();
        _clock = new FakeClock(Now);
        _source = SampleSource();
    }

    [Test]
    public async Task The_zip_has_the_manifest_the_data_files_and_the_latest_files_of_each_document()
    {
        var (entries, manifest) = await WriteZipAsync();

        var invoice = _source.DocumentPages[0][0];
        var note = _source.DocumentPages[1][0];
        Assert.That(entries.Keys, Is.EquivalentTo(new[]
        {
            "data/company.json", "data/customers.json", "data/products.json", "data/resolutions.json", "data/documents.json",
            "data/received_documents.json", "data/radian_events.json", "manifest.json",
            $"documents/SETP990000001_{invoice.Id:N}/signed.xml", $"documents/SETP990000001_{invoice.Id:N}/document.pdf",
            $"documents/SETP990000001_{invoice.Id:N}/attached-document.xml", $"documents/NC_1_{note.Id:N}/signed.xml",
        }));
        Assert.Multiple(() =>
        {
            Assert.That(Encoding.UTF8.GetString(entries[$"documents/SETP990000001_{invoice.Id:N}/signed.xml"]), Is.EqualTo("<Invoice/>"));
            Assert.That(manifest.Counts, Is.EqualTo(new BackupCounts(2, 1, 1, 2, 4, 1, 1)));
            Assert.That(manifest.MissingFiles, Is.Empty);
            Assert.That(manifest.Company.Nit, Is.EqualTo("900123456"));
        });

        using var manifestJson = JsonDocument.Parse(entries["manifest.json"]);
        var root = manifestJson.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("format_version").GetInt32(), Is.EqualTo(1));
            Assert.That(root.GetProperty("kind").GetString(), Is.EqualTo("manual"));
            Assert.That(root.GetProperty("generated_at").GetDateTimeOffset(), Is.EqualTo(Now));
            Assert.That(root.GetProperty("counts").GetProperty("document_files").GetInt32(), Is.EqualTo(4));
        });

        using var documents = JsonDocument.Parse(entries["data/documents.json"]);
        var first = documents.RootElement[0];
        Assert.Multiple(() =>
        {
            Assert.That(documents.RootElement.GetArrayLength(), Is.EqualTo(2));
            Assert.That(first.GetProperty("full_number").GetString(), Is.EqualTo("SETP990000001"));
            Assert.That(first.GetProperty("folder").GetString(), Is.EqualTo($"documents/SETP990000001_{invoice.Id:N}"));
            Assert.That(first.GetProperty("files").EnumerateArray().Select(file => file.GetString()),
                Is.EqualTo(new[] { "signed.xml", "attached-document.xml", "document.pdf" }));
            Assert.That(JsonDocument.Parse(entries["data/customers.json"]).RootElement.GetArrayLength(), Is.EqualTo(2));
            Assert.That(Encoding.UTF8.GetString(entries["data/company.json"]), Does.Contain("Bogotá"), "Accents stay readable.");
        });
    }

    [Test]
    public async Task A_file_missing_from_the_storage_is_listed_in_the_manifest_and_the_backup_goes_on()
    {
        var invoice = _source.DocumentPages[0][0];
        _storage.Files.Remove("c/invoice/pdf");

        var (entries, manifest) = await WriteZipAsync();

        var path = $"documents/SETP990000001_{invoice.Id:N}/document.pdf";
        Assert.Multiple(() =>
        {
            Assert.That(manifest.MissingFiles, Is.EqualTo(new[] { path }));
            Assert.That(entries.ContainsKey(path), Is.False);
            Assert.That(manifest.Counts.DocumentFiles, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task No_field_of_the_zip_names_a_secret_and_no_storage_key_leaks()
    {
        var (entries, _) = await WriteZipAsync();

        var names = new List<string>();
        foreach (var (path, content) in entries.Where(entry => entry.Key.EndsWith(".json", StringComparison.Ordinal) && entry.Key.StartsWith("data/", StringComparison.Ordinal) || entry.Key == "manifest.json"))
        {
            using var json = JsonDocument.Parse(content);
            CollectNames(json.RootElement, path, names);
        }

        var text = string.Concat(entries.Where(entry => entry.Key.EndsWith(".json", StringComparison.Ordinal)).Select(entry => Encoding.UTF8.GetString(entry.Value)));
        Assert.Multiple(() =>
        {
            Assert.That(names, Is.Not.Empty);
            Assert.That(names.Where(name => SecretFragments.Any(fragment => name.Split(':')[1].Contains(fragment, StringComparison.Ordinal))), Is.Empty);
            Assert.That(text, Does.Not.Contain("c/invoice/"), "The storage keys of the files are internal.");
        });
    }

    [Test]
    public async Task Unknown_file_kinds_such_as_the_zip_sent_to_the_dian_stay_out()
    {
        var invoice = _source.DocumentPages[0][0];
        _source.DocumentPages[0][0] = invoice with { Files = [.. invoice.Files, new BackupFile("sent_zip", "c/invoice/zip")] };
        _storage.Files["c/invoice/zip"] = [1, 2, 3];

        var (entries, manifest) = await WriteZipAsync();

        Assert.Multiple(() =>
        {
            Assert.That(entries.Keys.Where(path => path.EndsWith(".zip", StringComparison.Ordinal)), Is.Empty);
            Assert.That(manifest.Counts.DocumentFiles, Is.EqualTo(4));
        });
    }

    [Test]
    public void Turning_the_schedule_on_sets_the_first_run_at_the_start_of_the_next_colombian_day()
    {
        // 03:00 UTC on 2-mar is still 1-mar in Colombia: the next Colombian day starts on 2-mar at 05:00 UTC.
        Assert.Multiple(() =>
        {
            Assert.That(BackupRules.FirstRun(new DateTimeOffset(2026, 3, 2, 3, 0, 0, TimeSpan.Zero)),
                Is.EqualTo(new DateTimeOffset(2026, 3, 2, 5, 0, 0, TimeSpan.Zero)));
            Assert.That(BackupRules.FirstRun(Now), Is.EqualTo(new DateTimeOffset(2026, 3, 3, 5, 0, 0, TimeSpan.Zero)));
        });
    }

    [Test]
    public void A_weekly_schedule_runs_seven_colombian_days_later_and_a_monthly_one_a_calendar_month_later()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BackupRules.NextRun(BackupFrequency.Weekly, Now), Is.EqualTo(new DateTimeOffset(2026, 3, 9, 5, 0, 0, TimeSpan.Zero)));
            Assert.That(BackupRules.NextRun(BackupFrequency.Monthly, Now), Is.EqualTo(new DateTimeOffset(2026, 4, 2, 5, 0, 0, TimeSpan.Zero)));
            Assert.That(BackupRules.NextRun(BackupFrequency.Monthly, new DateTimeOffset(2026, 1, 31, 12, 0, 0, TimeSpan.Zero)),
                Is.EqualTo(new DateTimeOffset(2026, 2, 28, 5, 0, 0, TimeSpan.Zero)), "One month after the 31st is the last day of February.");
            Assert.That(() => BackupRules.NextRun(BackupFrequency.Off, Now), Throws.InstanceOf<ArgumentOutOfRangeException>());
        });
    }

    [Test]
    public void Cleanup_keeps_the_last_four_scheduled_backups_of_each_company_and_the_manual_ones_still_valid()
    {
        var other = Guid.CreateVersion7();
        var scheduled = Enumerable.Range(1, 6).Select(days => Ready(CompanyId, BackupKind.Scheduled, Now.AddDays(-7 * days))).ToList();
        var otherScheduled = Enumerable.Range(1, 3).Select(days => Ready(other, BackupKind.Scheduled, Now.AddDays(-30 * days))).ToList();
        var expiredManual = Ready(CompanyId, BackupKind.Manual, Now.AddDays(-8));
        var validManual = Ready(CompanyId, BackupKind.Manual, Now.AddDays(-6));

        var deleted = BackupRules.ToDelete([.. scheduled, .. otherScheduled, expiredManual, validManual], Now);

        Assert.That(deleted, Is.EquivalentTo(new[] { scheduled[4], scheduled[5], expiredManual }));
    }

    [Test]
    public async Task A_second_backup_cannot_be_requested_while_one_is_pending()
    {
        var first = await RequestAsync();
        var second = await RequestAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first.IsSuccess, Is.True);
            Assert.That(second.IsSuccess, Is.False);
            Assert.That(second.Error, Is.EqualTo(BackupErrors.AlreadyPending));
            Assert.That(second.Error.Type, Is.EqualTo(ErrorType.Conflict));
            Assert.That(_backups.Backups, Has.Count.EqualTo(1));
            Assert.That(_outbox.Messages, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task A_request_queues_the_worker_message_touches_the_schedule_lock_and_is_audited()
    {
        var userId = Guid.CreateVersion7();
        var response = await RequestAsync(new FakeTenant { Actor = ActorType.User, CompanyId = CompanyId, UserId = userId });

        var backup = _backups.Backups.Single();
        Assert.Multiple(() =>
        {
            Assert.That(response.Value.Status, Is.EqualTo("pending"));
            Assert.That(response.Value.Kind, Is.EqualTo("manual"));
            Assert.That(response.Value.RequestedBy, Is.EqualTo("user"));
            Assert.That(backup.RequestedById, Is.EqualTo(userId));
            Assert.That(_outbox.Messages.Single(), Is.EqualTo((OutboxMessageTypes.GenerateCompanyBackup,
                (object?)new GenerateCompanyBackupPayload(backup.Id), (Guid?)CompanyId)));
            Assert.That(_backups.Schedules.Single().LastRequestedAt, Is.EqualTo(Now), "Concurrent requests collide on this row.");
            Assert.That(_audit.Recorded.Single().Action, Is.EqualTo(AuditActions.CompanyBackupRequested));
            Assert.That(_audit.Recorded.Single().EntityId, Is.EqualTo(backup.Id.ToString()));
            Assert.That(_audit.Recorded.Single().Changes!["kind"]!.GetValue<string>(), Is.EqualTo("manual"));
        });
    }

    [Test]
    public async Task A_finished_backup_lets_the_company_request_another()
    {
        var backup = Ready(CompanyId, BackupKind.Manual, Now.AddDays(-1));
        _backups.Backups.Add(backup);

        var requested = await RequestAsync();

        Assert.That(requested.IsSuccess, Is.True);
    }

    [TestCase("off", "off", false)]
    [TestCase("weekly", "weekly", true)]
    [TestCase("monthly", "monthly", true)]
    public async Task Setting_the_frequency_sets_the_first_run_or_clears_it(string frequency, string expected, bool hasNextRun)
    {
        var response = await new SetBackupScheduleHandler(_backups, _clock, CompanyTenant()).HandleAsync(new SetBackupScheduleCommand(frequency), default);

        Assert.Multiple(() =>
        {
            Assert.That(response.Value.Frequency, Is.EqualTo(expected));
            Assert.That(response.Value.NextRunAt, Is.EqualTo(hasNextRun ? BackupRules.FirstRun(Now) : null));
            Assert.That(response.Value.ScheduledToKeep, Is.EqualTo(4));
            Assert.That(response.Value.ManualRetentionDays, Is.EqualTo(7));
        });
    }

    [Test]
    public async Task Repeating_the_same_frequency_keeps_the_next_run()
    {
        var next = Now.AddDays(3);
        _backups.Schedules.Add(new CompanyBackupSchedule { CompanyId = CompanyId, Frequency = BackupFrequency.Weekly, NextRunAt = next });

        var response = await new SetBackupScheduleHandler(_backups, _clock, CompanyTenant()).HandleAsync(new SetBackupScheduleCommand("weekly"), default);

        Assert.That(response.Value.NextRunAt, Is.EqualTo(next));
    }

    [TestCase("daily")]
    [TestCase("WEEKLY")]
    [TestCase(null)]
    public void The_schedule_only_accepts_off_weekly_or_monthly(string? frequency)
    {
        var result = new SetBackupScheduleValidator().Validate(new SetBackupScheduleCommand(frequency));

        Assert.That(result.Errors.Select(error => error.PropertyName), Is.EqualTo(new[] { "frequency" }));
    }

    [Test]
    public async Task Downloading_a_ready_backup_opens_its_zip_and_is_audited()
    {
        var backup = Ready(CompanyId, BackupKind.Manual, Now.AddHours(-1));
        _backups.Backups.Add(backup);
        _storage.Files[backup.StorageKey!] = [0x50, 0x4B];

        var result = await DownloadAsync(backup.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value.FileName, Is.EqualTo("respaldo-900123456-20260302.zip"));
            Assert.That(_audit.Recorded.Single().Action, Is.EqualTo(AuditActions.CompanyBackupDownloaded));
        });
        await result.Value.Content.DisposeAsync();
    }

    [Test]
    public async Task An_expired_backup_or_one_of_another_company_cannot_be_downloaded()
    {
        var expired = Ready(CompanyId, BackupKind.Manual, Now.AddDays(-8));
        var foreign = Ready(Guid.CreateVersion7(), BackupKind.Manual, Now.AddHours(-1));
        var pending = new CompanyBackup { Id = Guid.CreateVersion7(), CompanyId = CompanyId, Status = BackupStatus.Pending };
        _backups.Backups.AddRange([expired, foreign, pending]);

        var expiredResult = await DownloadAsync(expired.Id);
        var foreignResult = await DownloadAsync(foreign.Id);
        var pendingResult = await DownloadAsync(pending.Id);

        Assert.Multiple(() =>
        {
            Assert.That(expiredResult.Error, Is.EqualTo(BackupErrors.Expired));
            Assert.That(foreignResult.Error, Is.EqualTo(BackupErrors.NotFound));
            Assert.That(pendingResult.Error, Is.EqualTo(BackupErrors.NotReady));
            Assert.That(_audit.Recorded, Is.Empty);
        });
    }

    [Test]
    public async Task The_worker_builds_the_zip_stores_it_and_leaves_a_ready_notice()
    {
        var backup = Pending(BackupKind.Manual);

        await Generator().HandleAsync(BackupMessages.Generate(CompanyId, backup.Id), default);

        var key = BackupRules.StorageKeyOf(CompanyId, backup.Id);
        Assert.Multiple(() =>
        {
            Assert.That(backup.Status, Is.EqualTo(BackupStatus.Ready));
            Assert.That(backup.StorageKey, Is.EqualTo(key));
            Assert.That(backup.SizeBytes, Is.EqualTo(_storage.Files[key].LongLength));
            Assert.That(backup.StartedAt, Is.EqualTo(Now));
            Assert.That(backup.CompletedAt, Is.EqualTo(Now));
            Assert.That(backup.ExpiresAt, Is.EqualTo(Now.AddDays(7)));
            Assert.That(_notices.Added.Single().Type, Is.EqualTo("BackupReady"));
            Assert.That(_notices.Added.Single().Body, Does.Contain("09/03/2026"));
            Assert.That(_backups.Saves, Is.EqualTo(2), "Once as processing and once as ready.");
        });
        using var zip = new ZipArchive(new MemoryStream(_storage.Files[key]));
        Assert.That(zip.GetEntry("manifest.json"), Is.Not.Null);
    }

    [Test]
    public async Task A_scheduled_backup_has_no_expiry_date()
    {
        var backup = Pending(BackupKind.Scheduled);

        await Generator().HandleAsync(BackupMessages.Generate(CompanyId, backup.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(backup.ExpiresAt, Is.Null);
            Assert.That(_notices.Added.Single().Body, Does.Contain("últimos 4"));
        });
    }

    [Test]
    public async Task A_repeated_message_of_a_finished_backup_does_nothing()
    {
        var backup = Ready(CompanyId, BackupKind.Manual, Now.AddHours(-1));
        _backups.Backups.Add(backup);

        await Generator().HandleAsync(BackupMessages.Generate(CompanyId, backup.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(_backups.Saves, Is.Zero);
            Assert.That(_notices.Added, Is.Empty);
        });
    }

    [Test]
    public async Task When_the_worker_gives_up_the_backup_fails_with_a_spanish_reason_and_a_notice()
    {
        var backup = Pending(BackupKind.Manual);

        await Generator().OnFailedAsync(BackupMessages.Generate(CompanyId, backup.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(backup.Status, Is.EqualTo(BackupStatus.Failed));
            Assert.That(backup.ErrorMessage, Is.EqualTo(BackupErrors.FailureMessage));
            Assert.That(_notices.Added.Single().Type, Is.EqualTo("BackupFailed"));
        });
    }

    [Test]
    public void A_message_for_a_missing_backup_fails_for_good()
    {
        Assert.That(async () => await Generator().HandleAsync(BackupMessages.Generate(CompanyId, Guid.CreateVersion7()), default),
            Throws.InstanceOf<PermanentOutboxFailureException>());
    }

    [Test]
    public async Task The_scheduler_requests_the_due_backups_and_moves_their_next_run()
    {
        var waiting = Guid.CreateVersion7();
        _backups.Schedules.Add(new CompanyBackupSchedule { CompanyId = CompanyId, Frequency = BackupFrequency.Weekly, NextRunAt = Now.AddHours(-8) });
        _backups.Schedules.Add(new CompanyBackupSchedule { CompanyId = waiting, Frequency = BackupFrequency.Monthly, NextRunAt = Now.AddDays(-1) });
        _backups.Backups.Add(new CompanyBackup { Id = Guid.CreateVersion7(), CompanyId = waiting, Status = BackupStatus.Processing });
        _backups.Schedules.Add(new CompanyBackupSchedule { CompanyId = Guid.CreateVersion7(), Frequency = BackupFrequency.Weekly, NextRunAt = Now.AddDays(1) });

        await Scheduler().RunAsync(default);

        var scheduled = _backups.Backups.Single(backup => backup.CompanyId == CompanyId);
        Assert.Multiple(() =>
        {
            Assert.That(scheduled.Kind, Is.EqualTo(BackupKind.Scheduled));
            Assert.That(scheduled.RequestedByType, Is.EqualTo(ActorKind.System));
            Assert.That(_backups.Schedules[0].NextRunAt, Is.EqualTo(new DateTimeOffset(2026, 3, 9, 5, 0, 0, TimeSpan.Zero)));
            Assert.That(_backups.Schedules[1].NextRunAt, Is.EqualTo(Now.AddDays(-1)), "A company with a backup in progress waits.");
            Assert.That(_outbox.Messages, Has.Count.EqualTo(1));
            Assert.That(_audit.Recorded.Single().Changes!["kind"]!.GetValue<string>(), Is.EqualTo("scheduled"));
        });
    }

    [Test]
    public async Task A_failed_save_of_one_company_does_not_stop_the_scheduler()
    {
        var second = Guid.CreateVersion7();
        _backups.Schedules.Add(new CompanyBackupSchedule { CompanyId = CompanyId, Frequency = BackupFrequency.Weekly, NextRunAt = Now.AddHours(-2) });
        _backups.Schedules.Add(new CompanyBackupSchedule { CompanyId = second, Frequency = BackupFrequency.Weekly, NextRunAt = Now.AddHours(-1) });
        _backups.FailNextSave = true;

        await Scheduler().RunAsync(default);

        Assert.Multiple(() =>
        {
            Assert.That(_backups.Discards, Is.EqualTo(1));
            Assert.That(_backups.Saves, Is.EqualTo(1));
            Assert.That(_backups.Schedules[1].NextRunAt, Is.GreaterThan(Now));
        });
    }

    [Test]
    public async Task The_cleanup_deletes_the_expired_files_and_marks_the_backups_expired()
    {
        var expired = Ready(CompanyId, BackupKind.Manual, Now.AddDays(-8));
        var valid = Ready(CompanyId, BackupKind.Manual, Now.AddDays(-1));
        _backups.Backups.AddRange([expired, valid]);
        _storage.Files[expired.StorageKey!] = [1];
        _storage.Files[valid.StorageKey!] = [2];
        var expiredKey = expired.StorageKey!;

        await new CompanyBackupCleanup(_backups, _storage, _backups, _clock, NullLogger<CompanyBackupCleanup>.Instance).RunAsync(default);

        Assert.Multiple(() =>
        {
            Assert.That(expired.Status, Is.EqualTo(BackupStatus.Expired));
            Assert.That(expired.StorageKey, Is.Null);
            Assert.That(_storage.Deleted, Is.EqualTo(new[] { expiredKey }));
            Assert.That(valid.Status, Is.EqualTo(BackupStatus.Ready));
            Assert.That(BackupResponse.From(expired, Now).Status, Is.EqualTo("expired"));
        });
    }

    [Test]
    public void A_ready_manual_backup_past_its_date_reads_as_expired_before_the_cleanup_runs()
    {
        var backup = Ready(CompanyId, BackupKind.Manual, Now.AddDays(-7));

        Assert.That(BackupResponse.From(backup, Now).Status, Is.EqualTo("expired"));
    }

    private static FakeTenant CompanyTenant() => new() { Actor = ActorType.ApiKey, CompanyId = CompanyId };

    private Task<Result<BackupResponse>> RequestAsync(FakeTenant? tenant = null) =>
        new RequestCompanyBackupHandler(_backups, _outbox, _audit, _clock, tenant ?? CompanyTenant(), new FakeRequestOrigin())
            .HandleAsync(new RequestCompanyBackupCommand(), default);

    private Task<Result<BackupDownload>> DownloadAsync(Guid id)
    {
        var companies = new FakeCompanyRepository();
        var company = CompanySamples.Company();
        companies.Stored.Add(new Company
        {
            Id = CompanyId,
            IdentificationNumber = "900123456",
            Dv = "8",
            Name = company.Name,
            Email = company.Email,
            Phone = company.Phone,
            Address = company.Address,
        });
        return new DownloadCompanyBackupHandler(_backups, companies, _storage, _outbox, _audit, _clock, CompanyTenant(), new FakeRequestOrigin())
            .HandleAsync(new DownloadCompanyBackupCommand(id), default);
    }

    private GenerateCompanyBackupOutboxHandler Generator() =>
        new(_backups, _source, _storage, _notices, _backups, _clock, NullLogger<GenerateCompanyBackupOutboxHandler>.Instance);

    private CompanyBackupScheduler Scheduler() => new(
        _backups, _outbox, _audit, _backups, _clock, new FakeTenant { Actor = ActorType.System }, new FakeRequestOrigin(),
        NullLogger<CompanyBackupScheduler>.Instance);

    private CompanyBackup Pending(BackupKind kind)
    {
        var backup = new CompanyBackup { Id = Guid.CreateVersion7(), CompanyId = CompanyId, Status = BackupStatus.Pending, Kind = kind };
        _backups.Backups.Add(backup);
        return backup;
    }

    private static CompanyBackup Ready(Guid companyId, BackupKind kind, DateTimeOffset readyAt)
    {
        var id = Guid.CreateVersion7();
        return new CompanyBackup
        {
            Id = id,
            CompanyId = companyId,
            Status = BackupStatus.Ready,
            Kind = kind,
            CompletedAt = readyAt,
            ExpiresAt = BackupRules.ExpiresAt(kind, readyAt),
            StorageKey = BackupRules.StorageKeyOf(companyId, id),
            SizeBytes = 2,
        };
    }

    private async Task<(Dictionary<string, byte[]> Entries, BackupManifest Manifest)> WriteZipAsync()
    {
        using var output = new MemoryStream();
        var backup = new CompanyBackup { Id = Guid.CreateVersion7(), CompanyId = CompanyId, Kind = BackupKind.Manual };
        var manifest = await new CompanyBackupWriter(_source, _storage).WriteAsync(CompanyId, backup, Now, output, default);

        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            entries.Add(entry.FullName, copy.ToArray());
        }

        return (entries, manifest);
    }

    private static void CollectNames(JsonElement element, string path, List<string> names)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    names.Add($"{path}:{property.Name}");
                    CollectNames(property.Value, path, names);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectNames(item, path, names);
                }

                break;
        }
    }

    private FakeBackupSource SampleSource()
    {
        _storage.Files["c/invoice/signed"] = Encoding.UTF8.GetBytes("<Invoice/>");
        _storage.Files["c/invoice/attached"] = Encoding.UTF8.GetBytes("<AttachedDocument/>");
        _storage.Files["c/invoice/pdf"] = [0x25, 0x50, 0x44, 0x46];
        _storage.Files["c/note/signed"] = Encoding.UTF8.GetBytes("<CreditNote/>");
        var source = new FakeBackupSource
        {
            Company = new BackupCompany
            {
                Id = CompanyId,
                Nit = "900123456",
                Dv = "8",
                Name = "EMPRESA DE PRUEBAS",
                Email = "empresa@example.com",
                Address = "Calle 1, Bogotá",
                LiabilityIds = [14],
                Environments = [new BackupEnvironment("invoice", 2)],
                Software = [new BackupSoftware("invoice", 2, "https://vpfe-hab.dian.gov.co/WcfDianCustomerServices.svc")],
                Certificates = [new BackupCertificate("firma.p12", "CN=EMPRESA", "CN=CA", Now.AddYears(-1), Now.AddYears(1), true)],
                MailServer = new BackupMailServer(false, "smtp.example.com", 587, "tls", "facturas@example.com", "Facturas"),
            },
        };
        source.Customers.AddRange([
            new BackupCustomer { Id = Guid.CreateVersion7(), IdentificationNumber = "222222222222", Name = "CONSUMIDOR FINAL", IsActive = true },
            new BackupCustomer { Id = Guid.CreateVersion7(), IdentificationNumber = "900000001", Name = "CLIENTE", IsActive = false },
        ]);
        source.Products.Add(new BackupProduct { Id = Guid.CreateVersion7(), Code = "P1", Name = "Producto", SaleUnitPrice = 1000m, IsActive = true });
        source.Resolutions.Add(new BackupResolution { Id = Guid.CreateVersion7(), DocumentTypeId = 1, Prefix = "SETP", RangeFrom = 990000000, RangeTo = 995000000 });
        source.DocumentPages.Add([
            new BackupDocument
            {
                Id = Guid.CreateVersion7(),
                DocumentTypeId = 1,
                FullNumber = "SETP990000001",
                Status = "accepted",
                Files =
                [
                    new BackupFile("signed_xml", "c/invoice/signed"),
                    new BackupFile("attached_document", "c/invoice/attached"),
                    new BackupFile("pdf", "c/invoice/pdf"),
                ],
            },
        ]);
        source.DocumentPages.Add([
            new BackupDocument
            {
                Id = Guid.CreateVersion7(), DocumentTypeId = 4, FullNumber = "NC 1", Status = "accepted",
                Files = [new BackupFile("signed_xml", "c/note/signed")],
            },
        ]);
        source.Received.Add(new BackupReceivedDocument { Id = Guid.CreateVersion7(), SupplierName = "PROVEEDOR", Number = "F1", Cufe = "abc" });
        source.Events.Add(new BackupRadianEvent { Id = Guid.CreateVersion7(), EventId = 1, Cude = "def", Status = "accepted" });
        return source;
    }
}
