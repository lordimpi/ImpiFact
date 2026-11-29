using ImpiFact.Domain.Common;

namespace ImpiFact.Domain.Companies;

// Respaldos por empresa (fase 7b, T7, S6.1): un ZIP con los documentos y los datos de la empresa, sin secretos, que el
// Worker arma en segundo plano y guarda en el almacenamiento de archivos. La fila guarda solo la clave del archivo.

/// <summary>Un respaldo de la empresa (<c>company_backups</c>), pedido a mano o por la programación.</summary>
public sealed class CompanyBackup : TenantEntity
{
    public BackupStatus Status { get; set; }

    public BackupKind Kind { get; init; }

    /// <summary>Quién lo pidió: usuario del panel, API key, plataforma o el sistema (la programación).</summary>
    public ActorKind RequestedByType { get; init; }

    /// <summary>Id del usuario o de la API key que lo pidió; nulo para el sistema.</summary>
    public Guid? RequestedById { get; init; }

    /// <summary>Cuándo el Worker empezó a armarlo (el último intento).</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>Cuándo quedó listo o fallido.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    /// Cuándo vence el archivo de un respaldo manual (7 días después de quedar listo). Nulo en uno programado: se conserva
    /// mientras sea uno de los últimos programados de la empresa.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Clave del ZIP en el almacenamiento de archivos; nula antes de quedar listo y después de borrarlo.</summary>
    public string? StorageKey { get; set; }

    public long? SizeBytes { get; set; }

    /// <summary>Motivo de la falla, en español y sin detalles internos.</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Si todavía no terminó: solo puede haber uno así por empresa.</summary>
    public bool IsActive => Status is BackupStatus.Pending or BackupStatus.Processing;
}

/// <summary>Estado de un respaldo (<c>company_backups.status</c>).</summary>
public enum BackupStatus : short
{
    Pending = 0,
    Processing = 1,
    Ready = 2,
    Failed = 3,

    /// <summary>Su archivo ya se borró (venció o salió de los últimos programados).</summary>
    Expired = 4,
}

/// <summary>Cómo se pidió un respaldo (<c>company_backups.kind</c>).</summary>
public enum BackupKind : short
{
    Manual = 0,
    Scheduled = 1,
}

/// <summary>Cada cuánto se genera un respaldo programado.</summary>
public enum BackupFrequency : short
{
    Off = 0,
    Weekly = 1,
    Monthly = 2,
}

/// <summary>
/// Programación de los respaldos de la empresa (<c>company_backup_schedules</c>), una fila por empresa. También sirve de
/// cerrojo: cada solicitud de respaldo la cambia, así dos solicitudes simultáneas chocan en su versión de fila y solo una
/// crea el respaldo.
/// </summary>
public sealed class CompanyBackupSchedule : TenantRecord
{
    public BackupFrequency Frequency { get; set; }

    /// <summary>Desde cuándo toca el próximo respaldo programado; nulo con la programación apagada.</summary>
    public DateTimeOffset? NextRunAt { get; set; }

    /// <summary>Cuándo se pidió el último respaldo, a mano o por la programación.</summary>
    public DateTimeOffset? LastRequestedAt { get; set; }
}
