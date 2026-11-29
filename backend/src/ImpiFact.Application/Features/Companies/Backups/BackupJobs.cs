using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Maintenance;
using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Abstractions.Persistence;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Domain.Companies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ImpiFact.Application.Features.Companies.Backups;

/// <summary>
/// Tarea diaria <c>CompanyBackupScheduler</c> (fase 7b, T7): pide el respaldo programado de cada empresa cuya programación
/// ya toca y corre su próxima fecha una semana o un mes (<see cref="BackupRules.NextRun"/>).
/// </summary>
/// <remarks>
/// Cada empresa se guarda aparte: la falla de una se registra y no detiene a las demás. Si la empresa ya tiene un respaldo
/// pendiente o en proceso, su fecha no cambia y se intenta en la próxima corrida. Repetir la corrida el mismo día no pide
/// otro, porque la fecha ya quedó en el futuro.
/// </remarks>
internal sealed class CompanyBackupScheduler(
    ICompanyBackups backups,
    IOutbox outbox,
    IAuditTrail audit,
    IUnitOfWork unitOfWork,
    IClock clock,
    ITenantContext tenant,
    IRequestOrigin origin,
    ILogger<CompanyBackupScheduler> logger) : IScheduledJob
{
    /// <summary>Programaciones que atiende cada corrida; las que sobren quedan para la siguiente.</summary>
    internal const int MaxPerRun = 500;

    public string Name => "CompanyBackupScheduler";

    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var companyIds = (await backups.ListDueSchedulesAsync(now, MaxPerRun, ct)).Select(schedule => schedule.CompanyId).ToList();
        var requested = 0;
        foreach (var companyId in companyIds)
        {
            try
            {
                var schedule = await backups.GetScheduleAsync(companyId, ct);
                if (schedule is not { Frequency: not BackupFrequency.Off })
                {
                    continue;
                }

                var result = await new BackupOperations(backups, outbox, audit, clock, tenant, origin).RequestAsync(companyId, BackupKind.Scheduled, ct);
                if (!result.IsSuccess)
                {
                    logger.LogInformation("Company {CompanyId} already has a backup in progress; its scheduled backup waits for the next run.", companyId);
                    continue;
                }

                schedule.NextRunAt = BackupRules.NextRun(schedule.Frequency, now);
                await unitOfWork.SaveChangesAsync(ct);
                requested++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                backups.Discard();
                logger.LogError(exception, "Could not request the scheduled backup of company {CompanyId}.", companyId);
            }
        }

        logger.LogInformation("Backup scheduler checked {DueCount} due schedules and requested {RequestedCount} backups.", companyIds.Count, requested);
    }
}

/// <summary>
/// Tarea diaria <c>CompanyBackupCleanup</c> (fase 7b, T7): borra del almacenamiento el archivo de los respaldos manuales
/// vencidos y de los programados que ya no están entre los últimos <see cref="BackupRules.ScheduledToKeep"/> de su empresa,
/// y los deja vencidos (<c>expired</c>). Primero borra el archivo y después guarda la fila: si el guardado falla, la próxima
/// corrida lo intenta otra vez y borrar un archivo que ya no existe no hace nada.
/// </summary>
internal sealed class CompanyBackupCleanup(
    ICompanyBackups backups, IBlobStorage storage, IUnitOfWork unitOfWork, IClock clock, ILogger<CompanyBackupCleanup> logger) : IScheduledJob
{
    public string Name => "CompanyBackupCleanup";

    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var expired = BackupRules.ToDelete(await backups.ListReadyAsync(ct), now)
            .Select(backup => (backup.CompanyId, backup.Id))
            .ToList();
        var deleted = 0;
        foreach (var (companyId, backupId) in expired)
        {
            try
            {
                var backup = await backups.FindAsync(companyId, backupId, ct);
                if (backup is not { Status: BackupStatus.Ready })
                {
                    continue;
                }

                if (backup.StorageKey is { } key)
                {
                    await storage.DeleteAsync(key, ct);
                }

                backup.Status = BackupStatus.Expired;
                backup.StorageKey = null;
                await unitOfWork.SaveChangesAsync(ct);
                deleted++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                backups.Discard();
                logger.LogError(exception, "Could not delete the file of backup {BackupId} of company {CompanyId}.", backupId, companyId);
            }
        }

        logger.LogInformation("Backup cleanup deleted the files of {DeletedCount} of {ExpiredCount} expired backups.", deleted, expired.Count);
    }
}

public static class BackupServiceCollectionExtensions
{
    /// <summary>
    /// Registra las tareas programadas de los respaldos (la programación y la limpieza). Solo los usa el Worker, desde el
    /// programador de Infrastructure; el handler del mensaje <c>GenerateCompanyBackup</c> lo registra <c>AddOutboxHandlers</c>.
    /// </summary>
    public static IServiceCollection AddCompanyBackupJobs(this IServiceCollection services)
    {
        services.AddScoped<IScheduledJob, CompanyBackupScheduler>();
        services.AddScoped<IScheduledJob, CompanyBackupCleanup>();
        return services;
    }
}
