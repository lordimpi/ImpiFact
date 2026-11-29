using System.Globalization;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Abstractions.Notifications;
using ImpiFact.Application.Abstractions.Persistence;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Domain.Companies;
using Microsoft.Extensions.Logging;

namespace ImpiFact.Application.Features.Companies.Backups;

/// <summary>
/// Handler del mensaje <c>GenerateCompanyBackup</c> en el Worker (fase 7b, T7): arma el ZIP del respaldo con
/// <see cref="CompanyBackupWriter"/> en un archivo temporal del disco (nunca entero en memoria), lo sube al almacenamiento de
/// archivos y deja el respaldo listo con un aviso en la campana.
/// </summary>
/// <remarks>
/// <para>
/// El ZIP va primero a un archivo temporal porque el almacenamiento necesita un flujo que se pueda rebobinar para conocer su
/// largo (S3 copiaría en memoria uno que no lo es). El archivo temporal se borra al cerrarlo.
/// </para>
/// <para>
/// Un mensaje repetido con el respaldo ya terminado no hace nada; con el respaldo en proceso (un intento anterior se cortó)
/// lo arma de nuevo y reemplaza el archivo de la misma clave. Si el Worker se rinde, <see cref="OnFailedAsync"/> lo deja
/// fallido con un motivo en español y avisa a la empresa.
/// </para>
/// </remarks>
internal sealed class GenerateCompanyBackupOutboxHandler(
    ICompanyBackups backups,
    ICompanyBackupSource source,
    IBlobStorage storage,
    ICompanyNotifications notices,
    IUnitOfWork unitOfWork,
    IClock clock,
    ILogger<GenerateCompanyBackupOutboxHandler> logger) : IOutboxMessageHandler
{
    internal const string ReadyNotice = "BackupReady";

    internal const string FailedNotice = "BackupFailed";

    public string MessageType => OutboxMessageTypes.GenerateCompanyBackup;

    public async Task HandleAsync(OutboxMessageContext message, CancellationToken ct)
    {
        var (companyId, backup) = await FindAsync(message, ct);
        if (!backup.IsActive)
        {
            logger.LogInformation("Backup {BackupId} is already {Status}; the repeated message does nothing.", backup.Id, backup.Status);
            return;
        }

        backup.Status = BackupStatus.Processing;
        backup.StartedAt = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);

        var key = BackupRules.StorageKeyOf(companyId, backup.Id);
        var temporary = Path.Combine(Path.GetTempPath(), $"impifact-backup-{backup.Id:N}-{Guid.NewGuid():N}.zip");
        long size;
        BackupManifest manifest;
        await using (var file = new FileStream(
            temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose))
        {
            try
            {
                manifest = await new CompanyBackupWriter(source, storage).WriteAsync(companyId, backup, clock.UtcNow, file, ct);
            }
            catch (InvalidOperationException exception)
            {
                throw new PermanentOutboxFailureException(exception.Message, exception);
            }

            size = file.Length;
            file.Position = 0;
            await storage.PutAsync(key, file, "application/zip", ct);
        }

        var now = clock.UtcNow;
        backup.Status = BackupStatus.Ready;
        backup.CompletedAt = now;
        backup.StorageKey = key;
        backup.SizeBytes = size;
        backup.ExpiresAt = BackupRules.ExpiresAt(backup.Kind, now);
        backup.ErrorMessage = null;
        notices.Add(companyId, ReadyNotice, "El respaldo está listo", ReadyBody(backup));
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation(
            "Backup {BackupId} of company {CompanyId} is ready: {Documents} documents, {Files} files, {Missing} missing files, {Size} bytes.",
            backup.Id, companyId, manifest.Counts.Documents, manifest.Counts.DocumentFiles, manifest.MissingFiles.Count, size);
    }

    public async Task OnFailedAsync(OutboxMessageContext message, CancellationToken ct)
    {
        var (companyId, backup) = await FindAsync(message, ct);
        if (!backup.IsActive)
        {
            return;
        }

        backup.Status = BackupStatus.Failed;
        backup.CompletedAt = clock.UtcNow;
        backup.ErrorMessage = BackupErrors.FailureMessage;
        notices.Add(companyId, FailedNotice, "No se pudo generar el respaldo", BackupErrors.FailureMessage);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task<(Guid CompanyId, CompanyBackup Backup)> FindAsync(OutboxMessageContext message, CancellationToken ct)
    {
        var companyId = message.CompanyId
            ?? throw new PermanentOutboxFailureException($"Outbox message {message.MessageId} has no company.");
        var backupId = message.GetPayload<GenerateCompanyBackupPayload>().BackupId;
        var backup = await backups.FindAsync(companyId, backupId, ct)
            ?? throw new PermanentOutboxFailureException($"Backup {backupId} does not exist.");
        return (companyId, backup);
    }

    private static string ReadyBody(CompanyBackup backup) => backup.ExpiresAt is { } expires
        ? "Ya puede descargar el respaldo de la empresa desde Configuración › Respaldos. El archivo se puede descargar hasta el "
            + CertificateDays.ColombiaDate(expires).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) + "."
        : "Ya puede descargar el respaldo programado de la empresa desde Configuración › Respaldos. Se conservan los últimos "
            + BackupRules.ScheduledToKeep.ToString(CultureInfo.InvariantCulture) + " respaldos programados.";
}
