using System.Text.Json.Serialization;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Platform;
using ImpiFact.Application.Abstractions.Results;

namespace ImpiFact.Application.Features.Platform.Monitoring;

/// <summary>
/// <c>GET /api/v1/platform/monitoring</c> (fase 7b, T2): el estado de la DIAN según las llamadas guardadas de la
/// última hora, la cola de trabajo y los errores recientes de todas las empresas. Operación de plataforma.
/// </summary>
public sealed record GetPlatformMonitoringQuery : ICompanyOptional;

/// <summary>El monitoreo de la plataforma en un momento.</summary>
public sealed record PlatformMonitoringResponse
{
    /// <summary>Hora en que se armó la respuesta.</summary>
    [JsonPropertyName("generated_at")]
    public DateTimeOffset GeneratedAt { get; init; }

    [JsonPropertyName("dian")]
    public PlatformDianStatus Dian { get; init; } = new();

    [JsonPropertyName("queue")]
    public PlatformQueue Queue { get; init; } = new();

    /// <summary>Los 20 errores más recientes de las dos fuentes, del más reciente al más viejo.</summary>
    [JsonPropertyName("recent_errors")]
    public IReadOnlyList<PlatformRecentError> RecentErrors { get; init; } = [];
}

/// <summary>Estado de la comunicación con la DIAN en la ventana de <see cref="WindowMinutes"/>.</summary>
public sealed record PlatformDianStatus
{
    /// <summary><c>ok</c>, <c>degraded</c> (la mayoría de las llamadas falló) o <c>unknown</c> (no hubo llamadas).</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = DianPlatformStatus.Unknown;

    [JsonPropertyName("window_minutes")]
    public int WindowMinutes { get; init; }

    /// <summary>Llamadas a la DIAN terminadas en la ventana (envíos y consultas de estado de todas las empresas).</summary>
    [JsonPropertyName("calls")]
    public int Calls { get; init; }

    /// <summary>Llamadas sin respuesta de la DIAN (no se pudo enviar, no llegó respuesta o el servicio no respondió).</summary>
    [JsonPropertyName("communication_failures")]
    public int CommunicationFailures { get; init; }

    /// <summary>Última llamada de la ventana con respuesta de la DIAN; nula si no hubo.</summary>
    [JsonPropertyName("last_answer_at")]
    public DateTimeOffset? LastAnswerAt { get; init; }

    /// <summary>Última falla de comunicación de la ventana; nula si no hubo.</summary>
    [JsonPropertyName("last_failure_at")]
    public DateTimeOffset? LastFailureAt { get; init; }
}

/// <summary>La cola de trabajo: la bandeja de salida, los documentos que esperan a la DIAN y los lotes.</summary>
public sealed record PlatformQueue
{
    [JsonPropertyName("outbox")]
    public PlatformOutboxQueue Outbox { get; init; } = new();

    [JsonPropertyName("documents")]
    public PlatformDocumentQueue Documents { get; init; } = new();

    [JsonPropertyName("batches")]
    public PlatformBatchQueue Batches { get; init; } = new();
}

/// <summary>Mensajes de la bandeja de salida (outbox) por estado.</summary>
public sealed record PlatformOutboxQueue
{
    [JsonPropertyName("pending")]
    public int Pending { get; init; }

    [JsonPropertyName("processing")]
    public int Processing { get; init; }

    [JsonPropertyName("done")]
    public int Done { get; init; }

    [JsonPropertyName("failed")]
    public int Failed { get; init; }

    /// <summary>Creación del mensaje pendiente más viejo; nula si no hay pendientes.</summary>
    [JsonPropertyName("oldest_pending_at")]
    public DateTimeOffset? OldestPendingAt { get; init; }

    /// <summary>Segundos que lleva esperando ese mensaje; nulo si no hay pendientes.</summary>
    [JsonPropertyName("oldest_pending_age_seconds")]
    public long? OldestPendingAgeSeconds { get; init; }
}

/// <summary>Documentos que esperan la respuesta de la DIAN.</summary>
public sealed record PlatformDocumentQueue
{
    /// <summary>Enviados, sin respuesta todavía.</summary>
    [JsonPropertyName("sent")]
    public int Sent { get; init; }

    /// <summary>Sin confirmar: se vuelven a consultar.</summary>
    [JsonPropertyName("unconfirmed")]
    public int Unconfirmed { get; init; }
}

/// <summary>Lotes de documentos en camino a la DIAN.</summary>
public sealed record PlatformBatchQueue
{
    /// <summary>Cerrados, esperando su envío.</summary>
    [JsonPropertyName("queued")]
    public int Queued { get; init; }

    /// <summary>Enviados, esperando los veredictos de la DIAN.</summary>
    [JsonPropertyName("sent")]
    public int Sent { get; init; }
}

/// <summary>Un error reciente de una empresa o del sistema.</summary>
public sealed record PlatformRecentError
{
    /// <summary><c>outbox</c> (bandeja de salida) o <c>document</c> (documento rechazado o fallido).</summary>
    [JsonPropertyName("source")]
    public string Source { get; init; } = "";

    /// <summary>Id del mensaje o del documento.</summary>
    [JsonPropertyName("id")]
    public Guid Id { get; init; }

    [JsonPropertyName("occurred_at")]
    public DateTimeOffset OccurredAt { get; init; }

    /// <summary>Empresa del error; nula en un mensaje del sistema.</summary>
    [JsonPropertyName("company_id")]
    public Guid? CompanyId { get; init; }

    /// <summary>Razón social de la empresa; nula en un mensaje del sistema.</summary>
    [JsonPropertyName("company_name")]
    public string? CompanyName { get; init; }

    /// <summary>NIT de la empresa, sin dígito de verificación; nulo en un mensaje del sistema.</summary>
    [JsonPropertyName("company_nit")]
    public string? CompanyNit { get; init; }

    /// <summary>En el outbox, el tipo del mensaje; en un documento, <c>rejected</c> o <c>failed</c>.</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = "";

    [JsonPropertyName("message")]
    public string Message { get; init; } = "";

    /// <summary>Número completo del documento (prefijo y número); nulo en el outbox.</summary>
    [JsonPropertyName("document_number")]
    public string? DocumentNumber { get; init; }
}

/// <summary>Regla del estado de la DIAN, la misma idea de la prueba de salud de la API: degradada si la mayoría falló.</summary>
public static class DianPlatformStatus
{
    public const string Ok = "ok";

    public const string Degraded = "degraded";

    public const string Unknown = "unknown";

    /// <summary>Ventana de las llamadas que se miran.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    /// <summary>Desconocido sin llamadas; degradado si más de la mitad fueron fallas de comunicación; si no, bien.</summary>
    public static string From(int calls, int failures) =>
        calls == 0 ? Unknown : failures * 2 > calls ? Degraded : Ok;
}

/// <summary>
/// Arma el monitoreo con cuatro lecturas. Cada fuente de errores trae a lo sumo el tope, así la mezcla de las dos nunca
/// deja por fuera uno de los 20 más recientes. Las políticas de la API ya exigen <c>platform:*</c> sin empresa; aquí se
/// confirma otra vez, por si una credencial de empresa llegara hasta el caso de uso.
/// </summary>
internal sealed class GetPlatformMonitoringHandler(IPlatformMonitoringReads reads, ITenantContext tenant, IClock clock)
    : IHandler<GetPlatformMonitoringQuery, PlatformMonitoringResponse>
{
    /// <summary>Errores recientes que se muestran.</summary>
    public const int RecentErrorsLimit = 20;

    public static readonly Error PlatformOnly =
        new("platform.platform_only", "Solo la plataforma puede ver el monitoreo.", ErrorType.Forbidden);

    public async Task<Result<PlatformMonitoringResponse>> HandleAsync(GetPlatformMonitoringQuery request, CancellationToken ct)
    {
        if (!IsPlatform(tenant))
        {
            return PlatformOnly;
        }

        var now = clock.UtcNow;
        var dian = await reads.DianCallsAsync(now - DianPlatformStatus.Window, ct);
        var queue = await reads.QueueAsync(ct);
        var outboxErrors = await reads.OutboxErrorsAsync(RecentErrorsLimit, ct);
        var documentErrors = await reads.DocumentErrorsAsync(RecentErrorsLimit, ct);
        return new PlatformMonitoringResponse
        {
            GeneratedAt = now,
            Dian = new PlatformDianStatus
            {
                Status = DianPlatformStatus.From(dian.Calls, dian.Failures),
                WindowMinutes = (int)DianPlatformStatus.Window.TotalMinutes,
                Calls = dian.Calls,
                CommunicationFailures = dian.Failures,
                LastAnswerAt = dian.LastAnswerAt,
                LastFailureAt = dian.LastFailureAt,
            },
            Queue = new PlatformQueue
            {
                Outbox = new PlatformOutboxQueue
                {
                    Pending = queue.OutboxPending,
                    Processing = queue.OutboxProcessing,
                    Done = queue.OutboxDone,
                    Failed = queue.OutboxFailed,
                    OldestPendingAt = queue.OldestPendingAt,
                    // Si el reloj del Worker va adelantado, la edad nunca sale negativa.
                    OldestPendingAgeSeconds = queue.OldestPendingAt is { } oldest
                        ? Math.Max(0, (long)Math.Floor((now - oldest).TotalSeconds))
                        : null,
                },
                Documents = new PlatformDocumentQueue { Sent = queue.DocumentsSent, Unconfirmed = queue.DocumentsUnconfirmed },
                Batches = new PlatformBatchQueue { Queued = queue.BatchesQueued, Sent = queue.BatchesSent },
            },
            RecentErrors = outboxErrors.Concat(documentErrors)
                .OrderByDescending(error => error.OccurredAt)
                .ThenByDescending(error => error.Id)
                .Take(RecentErrorsLimit)
                .Select(error => new PlatformRecentError
                {
                    Source = error.Source == PlatformErrorSource.Outbox ? "outbox" : "document",
                    Id = error.Id,
                    OccurredAt = error.OccurredAt,
                    CompanyId = error.CompanyId,
                    CompanyName = error.CompanyName,
                    CompanyNit = error.CompanyNit,
                    Type = error.Type,
                    Message = error.Message,
                    DocumentNumber = error.DocumentNumber,
                })
                .ToList(),
        };
    }

    /// <summary>
    /// La plataforma, sin empresa activa: el proceso del sistema o de la plataforma, o un usuario con <c>platform:*</c>.
    /// Es la misma regla del listado de empresas de la plataforma; aquí va aparte porque un módulo no usa los casos de
    /// uso de otro.
    /// </summary>
    private static bool IsPlatform(ITenantContext tenant) =>
        tenant.CompanyId is null
        && (tenant.Actor is ActorType.Platform or ActorType.System
            || (tenant.Actor == ActorType.User && tenant.Scopes.Contains(ApiScopes.Platform)));
}
