namespace ImpiFact.Application.Abstractions.Platform;

/// <summary>
/// Lecturas del monitoreo de la plataforma (<c>/plataforma/monitoreo</c>, fase 7b, T2): las llamadas a la DIAN que
/// quedaron guardadas, la bandeja de salida (outbox) y los documentos y lotes que esperan a la DIAN, y los errores
/// recientes. Los envíos los hace el Worker, así que todo sale de la base y no de la memoria del proceso de la API. Los
/// documentos y los lotes viven en el módulo Documents y las empresas en Company: por eso el módulo Platform lo pide por
/// este puerto. Solo lo usa la plataforma: lee todas las empresas.
/// </summary>
public interface IPlatformMonitoringReads
{
    /// <summary>
    /// Llamadas a la DIAN terminadas desde <paramref name="since"/> (inclusive), de todas las empresas y operaciones
    /// (envíos y consultas de estado): cuántas hubo, cuántas fueron fallas de comunicación y las horas de la última
    /// respuesta buena y de la última falla en esa ventana.
    /// </summary>
    Task<DianCallSummary> DianCallsAsync(DateTimeOffset since, CancellationToken ct);

    /// <summary>La cola: mensajes del outbox por estado, documentos que esperan respuesta de la DIAN y lotes en cola.</summary>
    Task<PlatformQueueSnapshot> QueueAsync(CancellationToken ct);

    /// <summary>
    /// Los <paramref name="take"/> mensajes del outbox con error más recientes que no terminaron bien (pendientes de
    /// reintento, en proceso o fallidos), del más reciente al más viejo.
    /// </summary>
    Task<IReadOnlyList<PlatformErrorRow>> OutboxErrorsAsync(int take, CancellationToken ct);

    /// <summary>
    /// Los <paramref name="take"/> documentos rechazados por la DIAN o fallidos más recientes, del más reciente al más
    /// viejo.
    /// </summary>
    Task<IReadOnlyList<PlatformErrorRow>> DocumentErrorsAsync(int take, CancellationToken ct);
}

/// <summary>Resumen de las llamadas a la DIAN de una ventana de tiempo.</summary>
/// <param name="Calls">Llamadas terminadas en la ventana.</param>
/// <param name="Failures">
/// Fallas de comunicación: sin respuesta HTTP (no se pudo enviar o no llegó respuesta) o una respuesta 5xx que no trae
/// una respuesta legible de la DIAN. Un rechazo o un SOAP Fault de la DIAN es una respuesta, no una falla.
/// </param>
/// <param name="LastAnswerAt">Fin de la última llamada con respuesta de la DIAN; nulo si no hubo.</param>
/// <param name="LastFailureAt">Fin de la última falla de comunicación; nulo si no hubo.</param>
public sealed record DianCallSummary(int Calls, int Failures, DateTimeOffset? LastAnswerAt, DateTimeOffset? LastFailureAt);

/// <summary>La cola de trabajo de la plataforma en este momento.</summary>
/// <param name="OldestPendingAt">Creación del mensaje pendiente más viejo del outbox; nulo si no hay pendientes.</param>
/// <param name="DocumentsSent">Documentos enviados a la DIAN que esperan su respuesta (<c>Sent</c>).</param>
/// <param name="DocumentsUnconfirmed">Documentos sin confirmar que se vuelven a consultar (<c>Unconfirmed</c>).</param>
/// <param name="BatchesQueued">Lotes cerrados que esperan su envío (<c>Queued</c>).</param>
/// <param name="BatchesSent">Lotes enviados que esperan los veredictos de la DIAN (<c>Sent</c>).</param>
public sealed record PlatformQueueSnapshot(
    int OutboxPending,
    int OutboxProcessing,
    int OutboxDone,
    int OutboxFailed,
    DateTimeOffset? OldestPendingAt,
    int DocumentsSent,
    int DocumentsUnconfirmed,
    int BatchesQueued,
    int BatchesSent);

/// <summary>De dónde sale un error reciente.</summary>
public enum PlatformErrorSource
{
    /// <summary>Un mensaje de la bandeja de salida con <c>last_error</c>.</summary>
    Outbox,

    /// <summary>Un documento rechazado por la DIAN o fallido.</summary>
    Document,
}

/// <summary>Un error reciente de alguna empresa (o del sistema, si el mensaje no es de una empresa).</summary>
/// <param name="OccurredAt">
/// Cuándo pasó: en el outbox, la hora en que quedó fallido o, si sigue reintentando, la de su creación (la base no
/// guarda la hora de cada intento); en un documento, su último cambio.
/// </param>
/// <param name="Type">En el outbox, el tipo del mensaje (por ejemplo <c>SendDocumentToDian</c>); en un documento, <c>rejected</c> o <c>failed</c>.</param>
/// <param name="Message">El error tal como quedó guardado; vacío si no hay texto.</param>
/// <param name="DocumentNumber">El número completo del documento (prefijo y número); nulo en el outbox.</param>
/// <param name="Id">Id de la fila (mensaje o documento), para ordenar igual dos errores de la misma hora.</param>
public sealed record PlatformErrorRow(
    PlatformErrorSource Source,
    Guid Id,
    DateTimeOffset OccurredAt,
    Guid? CompanyId,
    string? CompanyName,
    string? CompanyNit,
    string Type,
    string Message,
    string? DocumentNumber);
