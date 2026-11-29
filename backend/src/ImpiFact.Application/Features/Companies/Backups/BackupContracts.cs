using System.Text.Json.Serialization;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Features.Companies.Backups;

// Respaldos por empresa (fase 7b, T7, S6.1). La empresa los pide y los descarga con config:write en /api/v1/backups; la
// plataforma, para cualquier empresa, en /api/v1/platform/companies/{nit}/backups.

/// <summary><c>POST /api/v1/backups</c>: la empresa de la credencial pide un respaldo.</summary>
public sealed record RequestCompanyBackupCommand : ICommand;

/// <summary><c>GET /api/v1/backups</c>: los respaldos más recientes de la empresa de la credencial.</summary>
public sealed record ListCompanyBackupsQuery;

/// <summary>
/// <c>GET /api/v1/backups/{id}/download</c>. Es un comando porque deja el registro de auditoría de la descarga en su
/// transacción.
/// </summary>
public sealed record DownloadCompanyBackupCommand(Guid Id) : ICommand;

/// <summary><c>GET /api/v1/backups/schedule</c>.</summary>
public sealed record GetBackupScheduleQuery;

/// <summary><c>PUT /api/v1/backups/schedule</c>: <c>off</c>, <c>weekly</c> o <c>monthly</c>.</summary>
public sealed record SetBackupScheduleCommand([property: JsonPropertyName("frequency")] string? Frequency) : ICommand;

/// <summary><c>POST /api/v1/platform/companies/{nit}/backups</c>: la plataforma pide un respaldo de una empresa.</summary>
public sealed record RequestPlatformCompanyBackupCommand(string Nit) : ICommand, ICompanyOptional;

/// <summary><c>GET /api/v1/platform/companies/{nit}/backups</c>.</summary>
public sealed record ListPlatformCompanyBackupsQuery(string Nit) : ICompanyOptional;

/// <summary><c>GET /api/v1/platform/companies/{nit}/backups/{id}/download</c>.</summary>
public sealed record DownloadPlatformCompanyBackupCommand(string Nit, Guid Id) : ICommand, ICompanyOptional;

/// <summary>Un respaldo como lo ve el panel.</summary>
public sealed record BackupResponse
{
    [JsonPropertyName("id")]
    public Guid Id { get; init; }

    /// <summary><c>pending</c>, <c>processing</c>, <c>ready</c>, <c>failed</c> o <c>expired</c>.</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = "";

    /// <summary><c>manual</c> o <c>scheduled</c>.</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; init; } = "";

    /// <summary>Quién lo pidió: <c>user</c>, <c>api_key</c>, <c>platform</c> o <c>system</c> (la programación).</summary>
    [JsonPropertyName("requested_by")]
    public string RequestedBy { get; init; } = "";

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("started_at")]
    public DateTimeOffset? StartedAt { get; init; }

    [JsonPropertyName("completed_at")]
    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>Cuándo vence el archivo de uno manual; nulo en uno programado o sin terminar.</summary>
    [JsonPropertyName("expires_at")]
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Tamaño del ZIP en bytes; nulo antes de quedar listo.</summary>
    [JsonPropertyName("size_bytes")]
    public long? SizeBytes { get; init; }

    /// <summary>Motivo de la falla, en español; nulo si no falló.</summary>
    [JsonPropertyName("error")]
    public string? Error { get; init; }

    internal static BackupResponse From(CompanyBackup backup, DateTimeOffset now) => new()
    {
        Id = backup.Id,
        Status = BackupRules.StatusName(backup, now),
        Kind = BackupRules.KindName(backup.Kind),
        RequestedBy = backup.RequestedByType switch
        {
            Domain.Common.ActorKind.User => "user",
            Domain.Common.ActorKind.ApiKey => "api_key",
            Domain.Common.ActorKind.Platform => "platform",
            _ => "system",
        },
        CreatedAt = backup.CreatedAt,
        StartedAt = backup.StartedAt,
        CompletedAt = backup.CompletedAt,
        ExpiresAt = backup.ExpiresAt,
        SizeBytes = backup.SizeBytes,
        Error = backup.ErrorMessage,
    };
}

/// <summary>Los respaldos más recientes de la empresa, del más nuevo al más viejo.</summary>
public sealed record BackupListResponse
{
    [JsonPropertyName("items")]
    public IReadOnlyList<BackupResponse> Items { get; init; } = [];

    /// <summary>Si hay uno pendiente o en proceso: mientras tanto no se puede pedir otro.</summary>
    [JsonPropertyName("has_active")]
    public bool HasActive { get; init; }
}

/// <summary>La programación de los respaldos de la empresa.</summary>
public sealed record BackupScheduleResponse
{
    /// <summary><c>off</c>, <c>weekly</c> o <c>monthly</c>.</summary>
    [JsonPropertyName("frequency")]
    public string Frequency { get; init; } = "off";

    /// <summary>Desde cuándo toca el próximo respaldo programado; nulo con la programación apagada.</summary>
    [JsonPropertyName("next_run_at")]
    public DateTimeOffset? NextRunAt { get; init; }

    /// <summary>Respaldos programados que se conservan; los más viejos se borran.</summary>
    [JsonPropertyName("scheduled_to_keep")]
    public int ScheduledToKeep { get; init; } = BackupRules.ScheduledToKeep;

    /// <summary>Días que dura el archivo de un respaldo manual.</summary>
    [JsonPropertyName("manual_retention_days")]
    public int ManualRetentionDays { get; init; } = BackupRules.ManualRetentionDays;

    internal static BackupScheduleResponse From(CompanyBackupSchedule? schedule) => new()
    {
        Frequency = BackupRules.FrequencyName(schedule?.Frequency ?? BackupFrequency.Off),
        NextRunAt = schedule is { Frequency: not BackupFrequency.Off } ? schedule.NextRunAt : null,
    };
}

/// <summary>El ZIP para descargar; quien lo recibe libera el flujo.</summary>
public sealed record BackupDownload(Stream Content, string FileName);

/// <summary>Datos del mensaje <c>GenerateCompanyBackup</c>.</summary>
public sealed record GenerateCompanyBackupPayload(Guid BackupId);

/// <summary>Errores esperados de los respaldos.</summary>
public static class BackupErrors
{
    public static readonly Error AlreadyPending = new(
        "backup.already_pending",
        "Ya hay un respaldo en proceso para esta empresa. Espere a que termine para pedir otro.",
        ErrorType.Conflict);

    public static readonly Error NotFound = new("backup.not_found", "No existe ese respaldo.", ErrorType.NotFound);

    /// <summary>El archivo ya venció o se borró: es un 404 con su propio código.</summary>
    public static readonly Error Expired = new(
        "backup.expired", "El respaldo ya venció y su archivo se borró. Genere uno nuevo.", ErrorType.NotFound);

    public static readonly Error NotReady = new(
        "backup.not_ready", "El respaldo todavía no está listo para descargar.", ErrorType.Conflict);

    public static readonly Error Failed = new(
        "backup.failed", "Este respaldo no se pudo generar. Genere uno nuevo.", ErrorType.Conflict);

    public static readonly Error PlatformOnly = new(
        CompanyErrors.PlatformOnly.Code,
        "Solo el administrador de la plataforma puede generar respaldos de otras empresas.",
        ErrorType.Forbidden);

    public static readonly Error CompanyNotFound = new("company.not_found", "No existe una empresa con ese NIT.", ErrorType.NotFound);

    /// <summary>Texto del fallo que ven los usuarios; el detalle técnico queda solo en los registros del Worker.</summary>
    public const string FailureMessage = "No se pudo generar el respaldo. Intente de nuevo; si vuelve a fallar, contacte al soporte.";
}
