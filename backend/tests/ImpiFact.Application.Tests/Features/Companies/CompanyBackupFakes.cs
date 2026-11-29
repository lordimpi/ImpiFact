using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Abstractions.Notifications;
using ImpiFact.Application.Abstractions.Persistence;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Domain.Companies;
using ImpiFact.Domain.Documents;

namespace ImpiFact.Application.Tests.Features.Companies;

/// <summary>Respaldos y programaciones en memoria; cuenta los guardados y los descartes como la unidad de trabajo.</summary>
public sealed class FakeCompanyBackups : ICompanyBackups, IUnitOfWork
{
    public List<CompanyBackup> Backups { get; } = [];

    public List<CompanyBackupSchedule> Schedules { get; } = [];

    public int Saves { get; private set; }

    public int Discards { get; private set; }

    /// <summary>Si el próximo guardado falla, como un choque entre solicitudes.</summary>
    public bool FailNextSave { get; set; }

    public Task<CompanyBackup?> FindAsync(Guid companyId, Guid backupId, CancellationToken ct) =>
        Task.FromResult(Backups.SingleOrDefault(backup => backup.CompanyId == companyId && backup.Id == backupId));

    public Task<bool> HasActiveAsync(Guid companyId, CancellationToken ct) =>
        Task.FromResult(Backups.Any(backup => backup.CompanyId == companyId && backup.IsActive));

    public Task<IReadOnlyList<CompanyBackup>> ListRecentAsync(Guid companyId, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CompanyBackup>>([.. Backups.Where(backup => backup.CompanyId == companyId).Reverse().Take(limit)]);

    public Task<CompanyBackupSchedule?> GetScheduleAsync(Guid companyId, CancellationToken ct) =>
        Task.FromResult(Schedules.SingleOrDefault(schedule => schedule.CompanyId == companyId));

    public Task<IReadOnlyList<CompanyBackupSchedule>> ListDueSchedulesAsync(DateTimeOffset now, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CompanyBackupSchedule>>(
        [
            .. Schedules.Where(schedule => schedule.Frequency != BackupFrequency.Off && schedule.NextRunAt <= now)
                .OrderBy(schedule => schedule.NextRunAt).Take(limit),
        ]);

    public Task<IReadOnlyList<CompanyBackup>> ListReadyAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CompanyBackup>>([.. Backups.Where(backup => backup.Status == BackupStatus.Ready)]);

    public void Add<TEntity>(TEntity entity)
        where TEntity : class
    {
        switch (entity)
        {
            case CompanyBackup backup:
                Backups.Add(backup);
                break;
            case CompanyBackupSchedule schedule:
                Schedules.Add(schedule);
                break;
            default:
                throw new NotSupportedException(typeof(TEntity).Name);
        }
    }

    public int MarkedRequested { get; private set; }

    public void MarkRequested(CompanyBackupSchedule schedule) => MarkedRequested++;

    public void Discard() => Discards++;

    public Task<int> SaveChangesAsync(CancellationToken ct)
    {
        if (FailNextSave)
        {
            FailNextSave = false;
            throw new PersistenceConflictException("Simulated conflict.", new InvalidOperationException());
        }

        Saves++;
        return Task.FromResult(1);
    }

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken ct) => throw new NotSupportedException();
}

/// <summary>Datos de una empresa de prueba para el ZIP, con páginas de documentos fijas.</summary>
public sealed class FakeBackupSource : ICompanyBackupSource
{
    public BackupCompany? Company { get; set; }

    public List<BackupCustomer> Customers { get; } = [];

    public List<BackupProduct> Products { get; } = [];

    public List<BackupResolution> Resolutions { get; } = [];

    public List<List<BackupDocument>> DocumentPages { get; } = [];

    public List<BackupReceivedDocument> Received { get; } = [];

    public List<BackupRadianEvent> Events { get; } = [];

    public Task<BackupCompany?> GetCompanyAsync(Guid companyId, CancellationToken ct) =>
        Task.FromResult(Company?.Id == companyId ? Company : null);

    public IAsyncEnumerable<BackupCustomer> CustomersAsync(Guid companyId, CancellationToken ct) => Stream(Customers);

    public IAsyncEnumerable<BackupProduct> ProductsAsync(Guid companyId, CancellationToken ct) => Stream(Products);

    public IAsyncEnumerable<BackupResolution> ResolutionsAsync(Guid companyId, CancellationToken ct) => Stream(Resolutions);

    public IAsyncEnumerable<IReadOnlyList<BackupDocument>> DocumentPagesAsync(Guid companyId, CancellationToken ct) =>
        Stream(DocumentPages.Select(page => (IReadOnlyList<BackupDocument>)page));

    public IAsyncEnumerable<BackupReceivedDocument> ReceivedDocumentsAsync(Guid companyId, CancellationToken ct) => Stream(Received);

    public IAsyncEnumerable<BackupRadianEvent> RadianEventsAsync(Guid companyId, CancellationToken ct) => Stream(Events);

    private static async IAsyncEnumerable<T> Stream<T>(IEnumerable<T> items, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return item;
        }
    }
}

/// <summary>Almacenamiento de archivos en memoria.</summary>
public sealed class FakeBlobStorage : IBlobStorage
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public List<string> Deleted { get; } = [];

    public StorageProvider Provider => StorageProvider.Local;

    public async Task<string> PutAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, ct);
        Files[key] = copy.ToArray();
        return key;
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken ct) =>
        Files.TryGetValue(key, out var content)
            ? Task.FromResult<Stream>(new MemoryStream(content, writable: false))
            : throw new BlobNotFoundException(key);

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        Deleted.Add(key);
        Files.Remove(key);
        return Task.CompletedTask;
    }

    public Uri CreateSignedUrl(string key, TimeSpan lifetime) => throw new NotSupportedException();
}

/// <summary>Bandeja de salida en memoria.</summary>
public sealed class FakeBackupOutbox : IOutbox
{
    public List<(string Type, object? Payload, Guid? CompanyId)> Messages { get; } = [];

    public Task<Guid> EnqueueAsync<TPayload>(string type, TPayload payload, Guid? companyId, DateTimeOffset? notBefore, CancellationToken ct)
    {
        Messages.Add((type, payload, companyId));
        return Task.FromResult(Guid.CreateVersion7());
    }
}

public sealed class FakeCompanyNotifications : ICompanyNotifications
{
    public List<(Guid CompanyId, string Type, string Title, string Body)> Added { get; } = [];

    public void Add(Guid companyId, string type, string title, string body) => Added.Add((companyId, type, title, body));
}

public sealed class FakeRequestOrigin : IRequestOrigin
{
    public string? CorrelationId => null;

    public string? Ip => null;

    public string? UserAgent => null;

    public Guid? ApiKeyId { get; init; }
}

/// <summary>Un mensaje de la bandeja como lo recibe el handler del Worker.</summary>
public static class BackupMessages
{
    public static OutboxMessageContext Generate(Guid companyId, Guid backupId, int attempt = 1) => new(
        Guid.CreateVersion7(),
        companyId,
        OutboxMessageTypes.GenerateCompanyBackup,
        new JsonObject { ["backup_id"] = backupId.ToString() },
        attempt,
        new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower });
}
