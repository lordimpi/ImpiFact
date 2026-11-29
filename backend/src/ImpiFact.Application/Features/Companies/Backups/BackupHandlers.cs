using System.Text.Json.Nodes;
using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Features.Companies.Backups;

/// <summary>
/// Lo que comparten los casos de uso de los respaldos de la empresa y de la plataforma: pedir uno (también la
/// programación), listarlos y abrir el ZIP de uno listo.
/// </summary>
internal sealed class BackupOperations(
    ICompanyBackups backups, IOutbox outbox, IAuditTrail audit, IClock clock, ITenantContext tenant, IRequestOrigin origin)
{
    /// <summary>
    /// Pide un respaldo: lo deja pendiente, encola su mensaje para el Worker y lo registra en la auditoría
    /// (<c>company.backup_requested</c>), todo en la transacción del comando. Solo uno pendiente o en proceso por empresa:
    /// otro responde 409 (<see cref="BackupErrors.AlreadyPending"/>). La solicitud cambia la fila de la programación, así
    /// dos solicitudes simultáneas chocan en su versión y la segunda también responde 409.
    /// </summary>
    public async Task<Result<CompanyBackup>> RequestAsync(Guid companyId, BackupKind kind, CancellationToken ct)
    {
        // The schedule row is the lock and is read first. With READ COMMITTED, a backup that another request commits
        // after this read either shows up in HasActiveAsync or makes the row_version check of this save fail (409).
        var schedule = await backups.GetScheduleAsync(companyId, ct);
        if (await backups.HasActiveAsync(companyId, ct))
        {
            return BackupErrors.AlreadyPending;
        }

        var now = clock.UtcNow;
        if (schedule is null)
        {
            schedule = new CompanyBackupSchedule { CompanyId = companyId, Frequency = BackupFrequency.Off };
            backups.Add(schedule);
        }
        else
        {
            backups.MarkRequested(schedule);
        }

        schedule.LastRequestedAt = now;
        var actor = AuditActors.Resolve(null, tenant, origin);
        var backup = new CompanyBackup
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            Status = BackupStatus.Pending,
            Kind = kind,
            RequestedByType = KindOf(actor.Type),
            RequestedById = actor.Id,
        };
        backups.Add(backup);
        await outbox.EnqueueAsync(
            OutboxMessageTypes.GenerateCompanyBackup, new GenerateCompanyBackupPayload(backup.Id), companyId, notBefore: null, ct);
        audit.Record(new AuditEntry(
            AuditActions.CompanyBackupRequested, AuditEntityTypes.Backup, backup.Id.ToString(), companyId,
            new JsonObject { ["kind"] = BackupRules.KindName(kind) }));
        return backup;
    }

    public async Task<BackupListResponse> ListAsync(Guid companyId, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var recent = await backups.ListRecentAsync(companyId, BackupRules.ListLimit, ct);
        return new BackupListResponse
        {
            Items = [.. recent.Select(backup => BackupResponse.From(backup, now))],
            HasActive = recent.Any(backup => backup.IsActive) || await backups.HasActiveAsync(companyId, ct),
        };
    }

    /// <summary>
    /// Abre el ZIP de un respaldo listo y registra la descarga (<c>company.backup_downloaded</c>). Uno de otra empresa
    /// responde 404 como uno que no existe; uno vencido, 404 con <see cref="BackupErrors.Expired"/>.
    /// </summary>
    public async Task<Result<BackupDownload>> DownloadAsync(IBlobStorage storage, Guid companyId, string nit, Guid backupId, CancellationToken ct)
    {
        var backup = await backups.FindAsync(companyId, backupId, ct);
        if (backup is null)
        {
            return BackupErrors.NotFound;
        }

        if (BackupRules.IsExpired(backup, clock.UtcNow))
        {
            return BackupErrors.Expired;
        }

        if (backup.Status == BackupStatus.Failed)
        {
            return BackupErrors.Failed;
        }

        if (backup.Status != BackupStatus.Ready || backup.StorageKey is null)
        {
            return BackupErrors.NotReady;
        }

        Stream content;
        try
        {
            content = await storage.OpenReadAsync(backup.StorageKey, ct);
        }
        catch (BlobNotFoundException)
        {
            return BackupErrors.Expired;
        }

        audit.Record(new AuditEntry(
            AuditActions.CompanyBackupDownloaded, AuditEntityTypes.Backup, backup.Id.ToString(), companyId,
            new JsonObject { ["kind"] = BackupRules.KindName(backup.Kind) }));
        return new BackupDownload(content, BackupRules.FileNameOf(nit, backup));
    }

    private static ActorKind KindOf(ActorType type) => type switch
    {
        ActorType.User => ActorKind.User,
        ActorType.ApiKey => ActorKind.ApiKey,
        ActorType.Platform => ActorKind.Platform,
        ActorType.System => ActorKind.System,
        _ => ActorKind.Anonymous,
    };
}

internal sealed class RequestCompanyBackupHandler(
    ICompanyBackups backups, IOutbox outbox, IAuditTrail audit, IClock clock, ITenantContext tenant, IRequestOrigin origin)
    : IHandler<RequestCompanyBackupCommand, BackupResponse>
{
    public async Task<Result<BackupResponse>> HandleAsync(RequestCompanyBackupCommand request, CancellationToken ct)
    {
        var requested = await new BackupOperations(backups, outbox, audit, clock, tenant, origin)
            .RequestAsync(tenant.CompanyId!.Value, BackupKind.Manual, ct);
        return requested.IsSuccess ? BackupResponse.From(requested.Value, clock.UtcNow) : requested.Error;
    }
}

internal sealed class ListCompanyBackupsHandler(
    ICompanyBackups backups, IOutbox outbox, IAuditTrail audit, IClock clock, ITenantContext tenant, IRequestOrigin origin)
    : IHandler<ListCompanyBackupsQuery, BackupListResponse>
{
    public async Task<Result<BackupListResponse>> HandleAsync(ListCompanyBackupsQuery request, CancellationToken ct) =>
        await new BackupOperations(backups, outbox, audit, clock, tenant, origin).ListAsync(tenant.CompanyId!.Value, ct);
}

internal sealed class DownloadCompanyBackupHandler(
    ICompanyBackups backups,
    ICompanyRepository companies,
    IBlobStorage storage,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    ITenantContext tenant,
    IRequestOrigin origin)
    : IHandler<DownloadCompanyBackupCommand, BackupDownload>
{
    public async Task<Result<BackupDownload>> HandleAsync(DownloadCompanyBackupCommand request, CancellationToken ct)
    {
        var own = await CompanyAccess.OwnCompanyAsync(companies, tenant, nit: null, ct);
        if (!own.IsSuccess)
        {
            return own.Error;
        }

        return await new BackupOperations(backups, outbox, audit, clock, tenant, origin)
            .DownloadAsync(storage, own.Value.Id, own.Value.IdentificationNumber, request.Id, ct);
    }
}

internal sealed class GetBackupScheduleHandler(ICompanyBackups backups, ITenantContext tenant)
    : IHandler<GetBackupScheduleQuery, BackupScheduleResponse>
{
    public async Task<Result<BackupScheduleResponse>> HandleAsync(GetBackupScheduleQuery request, CancellationToken ct) =>
        BackupScheduleResponse.From(await backups.GetScheduleAsync(tenant.CompanyId!.Value, ct));
}

/// <summary>Solo acepta <c>off</c>, <c>weekly</c> o <c>monthly</c>.</summary>
internal sealed class SetBackupScheduleValidator : AbstractValidator<SetBackupScheduleCommand>
{
    public SetBackupScheduleValidator()
    {
        RuleFor(command => command.Frequency)
            .Must(frequency => BackupRules.ParseFrequency(frequency) is not null)
            .WithMessage("La frecuencia debe ser off, weekly o monthly.")
            .OverridePropertyName("frequency");
    }
}

/// <summary>
/// Cambia la programación. Al encenderla o cambiar la frecuencia, el primer respaldo programado toca al empezar el día
/// siguiente en Colombia (<see cref="BackupRules.FirstRun"/>); repetir la misma frecuencia no cambia la fecha.
/// </summary>
internal sealed class SetBackupScheduleHandler(ICompanyBackups backups, IClock clock, ITenantContext tenant)
    : IHandler<SetBackupScheduleCommand, BackupScheduleResponse>
{
    public async Task<Result<BackupScheduleResponse>> HandleAsync(SetBackupScheduleCommand request, CancellationToken ct)
    {
        var companyId = tenant.CompanyId!.Value;
        var frequency = BackupRules.ParseFrequency(request.Frequency)!.Value;
        var schedule = await backups.GetScheduleAsync(companyId, ct);
        if (schedule is null)
        {
            schedule = new CompanyBackupSchedule { CompanyId = companyId, Frequency = BackupFrequency.Off };
            backups.Add(schedule);
        }

        if (schedule.Frequency != frequency)
        {
            schedule.Frequency = frequency;
            schedule.NextRunAt = frequency == BackupFrequency.Off ? null : BackupRules.FirstRun(clock.UtcNow);
        }

        return BackupScheduleResponse.From(schedule);
    }
}

/// <summary>La empresa de una ruta de la plataforma, o el error que corresponde.</summary>
internal static class PlatformBackupAccess
{
    public static async Task<Result<Company>> CompanyAsync(ICompanyRepository companies, ITenantContext tenant, string nit, CancellationToken ct)
    {
        if (!CompanyAccess.IsPlatform(tenant))
        {
            return BackupErrors.PlatformOnly;
        }

        return await companies.FindByNitAsync(nit, ct) is { } company ? company : BackupErrors.CompanyNotFound;
    }
}

internal sealed class RequestPlatformCompanyBackupHandler(
    ICompanyBackups backups,
    ICompanyRepository companies,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    ITenantContext tenant,
    IRequestOrigin origin)
    : IHandler<RequestPlatformCompanyBackupCommand, BackupResponse>
{
    public async Task<Result<BackupResponse>> HandleAsync(RequestPlatformCompanyBackupCommand request, CancellationToken ct)
    {
        var company = await PlatformBackupAccess.CompanyAsync(companies, tenant, request.Nit, ct);
        if (!company.IsSuccess)
        {
            return company.Error;
        }

        var requested = await new BackupOperations(backups, outbox, audit, clock, tenant, origin)
            .RequestAsync(company.Value.Id, BackupKind.Manual, ct);
        return requested.IsSuccess ? BackupResponse.From(requested.Value, clock.UtcNow) : requested.Error;
    }
}

internal sealed class ListPlatformCompanyBackupsHandler(
    ICompanyBackups backups,
    ICompanyRepository companies,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    ITenantContext tenant,
    IRequestOrigin origin)
    : IHandler<ListPlatformCompanyBackupsQuery, BackupListResponse>
{
    public async Task<Result<BackupListResponse>> HandleAsync(ListPlatformCompanyBackupsQuery request, CancellationToken ct)
    {
        var company = await PlatformBackupAccess.CompanyAsync(companies, tenant, request.Nit, ct);
        if (!company.IsSuccess)
        {
            return company.Error;
        }

        return await new BackupOperations(backups, outbox, audit, clock, tenant, origin).ListAsync(company.Value.Id, ct);
    }
}

internal sealed class DownloadPlatformCompanyBackupHandler(
    ICompanyBackups backups,
    ICompanyRepository companies,
    IBlobStorage storage,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    ITenantContext tenant,
    IRequestOrigin origin)
    : IHandler<DownloadPlatformCompanyBackupCommand, BackupDownload>
{
    public async Task<Result<BackupDownload>> HandleAsync(DownloadPlatformCompanyBackupCommand request, CancellationToken ct)
    {
        var company = await PlatformBackupAccess.CompanyAsync(companies, tenant, request.Nit, ct);
        if (!company.IsSuccess)
        {
            return company.Error;
        }

        return await new BackupOperations(backups, outbox, audit, clock, tenant, origin)
            .DownloadAsync(storage, company.Value.Id, company.Value.IdentificationNumber, request.Id, ct);
    }
}
