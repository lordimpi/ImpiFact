using System.Globalization;
using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Features.Companies.Backups;

/// <summary>
/// Reglas de los respaldos (fase 7b, T7, S6.1; los plazos son supuestos del diseño): cuándo toca el próximo programado,
/// cuándo vence un archivo y cuáles se borran en la limpieza.
/// </summary>
internal static class BackupRules
{
    /// <summary>Días que dura el archivo de un respaldo manual después de quedar listo.</summary>
    public const int ManualRetentionDays = 7;

    /// <summary>Respaldos programados listos que se conservan por empresa; los más viejos se borran.</summary>
    public const int ScheduledToKeep = 4;

    /// <summary>Respaldos que muestra la lista (los más recientes).</summary>
    public const int ListLimit = 20;

    /// <summary>
    /// Primer respaldo programado al encender la programación (o al cambiar la frecuencia): el inicio del día siguiente en
    /// Colombia, así lo genera la corrida diaria del Worker de esa madrugada.
    /// </summary>
    public static DateTimeOffset FirstRun(DateTimeOffset now) =>
        CertificateDays.StartOfColombiaDay(CertificateDays.ColombiaDate(now).AddDays(1));

    /// <summary>
    /// Próximo respaldo después de uno programado que se pidió en <paramref name="now"/>: el inicio del día de Colombia una
    /// semana o un mes calendario después. Contar en días de Colombia, no en horas, evita que la corrida diaria se corra un
    /// día por segundos de diferencia. Un mes después del 31 es el último día del mes siguiente (por ejemplo, el 28 de febrero).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Con la programación apagada: no hay próximo respaldo.</exception>
    public static DateTimeOffset NextRun(BackupFrequency frequency, DateTimeOffset now)
    {
        var today = CertificateDays.ColombiaDate(now);
        var next = frequency switch
        {
            BackupFrequency.Weekly => today.AddDays(7),
            BackupFrequency.Monthly => today.AddMonths(1),
            _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "A schedule that is off has no next run."),
        };
        return CertificateDays.StartOfColombiaDay(next);
    }

    /// <summary>Vencimiento del archivo al quedar listo: 7 días para uno manual; ninguno para uno programado.</summary>
    public static DateTimeOffset? ExpiresAt(BackupKind kind, DateTimeOffset readyAt) =>
        kind == BackupKind.Manual ? readyAt.AddDays(ManualRetentionDays) : null;

    /// <summary>Si el respaldo ya no se puede descargar: su archivo se borró o venció.</summary>
    public static bool IsExpired(CompanyBackup backup, DateTimeOffset now) =>
        backup.Status == BackupStatus.Expired || (backup.Status == BackupStatus.Ready && backup.ExpiresAt is { } expires && expires <= now);

    /// <summary>
    /// Los respaldos listos cuyo archivo se borra en la limpieza: los manuales vencidos y, por empresa, los programados que
    /// no están entre los <see cref="ScheduledToKeep"/> más nuevos.
    /// </summary>
    public static IReadOnlyList<CompanyBackup> ToDelete(IEnumerable<CompanyBackup> ready, DateTimeOffset now)
    {
        var list = ready.Where(backup => backup.Status == BackupStatus.Ready).ToList();
        var expiredManual = list.Where(backup => backup.Kind == BackupKind.Manual && IsExpired(backup, now));
        var oldScheduled = list.Where(backup => backup.Kind == BackupKind.Scheduled)
            .GroupBy(backup => backup.CompanyId)
            .SelectMany(company => company
                .OrderByDescending(backup => backup.CompletedAt ?? backup.CreatedAt)
                .ThenByDescending(backup => backup.Id)
                .Skip(ScheduledToKeep));
        return [.. expiredManual.Concat(oldScheduled)];
    }

    /// <summary>Nombre del estado para la API: <c>expired</c> también para uno listo cuyo plazo ya pasó.</summary>
    public static string StatusName(CompanyBackup backup, DateTimeOffset now) => IsExpired(backup, now)
        ? "expired"
        : backup.Status switch
        {
            BackupStatus.Pending => "pending",
            BackupStatus.Processing => "processing",
            BackupStatus.Ready => "ready",
            BackupStatus.Failed => "failed",
            _ => "expired",
        };

    public static string KindName(BackupKind kind) => kind == BackupKind.Scheduled ? "scheduled" : "manual";

    public static string FrequencyName(BackupFrequency frequency) => frequency switch
    {
        BackupFrequency.Weekly => "weekly",
        BackupFrequency.Monthly => "monthly",
        _ => "off",
    };

    /// <summary>La frecuencia de un nombre de la API; nula si no es <c>off</c>, <c>weekly</c> ni <c>monthly</c>.</summary>
    public static BackupFrequency? ParseFrequency(string? name) => name switch
    {
        "off" => BackupFrequency.Off,
        "weekly" => BackupFrequency.Weekly,
        "monthly" => BackupFrequency.Monthly,
        _ => null,
    };

    /// <summary>Clave del ZIP en el almacenamiento de archivos: <c>{empresa}/backups/{respaldo}.zip</c>.</summary>
    public static string StorageKeyOf(Guid companyId, Guid backupId) =>
        string.Create(CultureInfo.InvariantCulture, $"{companyId:D}/backups/{backupId:D}.zip");

    /// <summary>Nombre del archivo que recibe quien lo descarga: <c>respaldo-{nit}-{aaaammdd}.zip</c>, fecha de Colombia.</summary>
    public static string FileNameOf(string nit, CompanyBackup backup) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"respaldo-{nit}-{CertificateDays.ColombiaDate(backup.CompletedAt ?? backup.CreatedAt):yyyyMMdd}.zip");
}
