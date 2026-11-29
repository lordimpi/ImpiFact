using Dapper;
using ImpiFact.Application.Abstractions.Persistence;
using ImpiFact.Application.Abstractions.Platform;
using ImpiFact.Domain.Documents;
using ImpiFact.Domain.Platform;
using ImpiFact.Infrastructure.Persistence;

namespace ImpiFact.Infrastructure.Platform;

/// <summary>
/// Lecturas del monitoreo de la plataforma con Dapper (una librería que ejecuta SQL escrito a mano). Es una lectura de
/// la plataforma: cruza todas las empresas a propósito.
/// </summary>
/// <remarks>
/// <para>
/// El estado de la DIAN sale de <c>dian_submissions</c>, la fila que el Worker guarda por cada llamada al servicio web
/// con su hora de fin, su código HTTP y lo que respondió la DIAN. Es la única fuente guardada con la hora de cada
/// llamada: el <c>DianCallMonitor</c> vive en la memoria de cada proceso y el de la API nunca ve los envíos del Worker.
/// Una falla de comunicación es lo mismo que cuenta ese monitor: sin respuesta HTTP (<c>http_status</c> nulo: no se
/// envió o no llegó respuesta) o una respuesta 5xx que no trae una respuesta legible de la DIAN (sin
/// <c>dian_status_description</c>; un SOAP Fault guarda ahí su motivo). Las llamadas sin terminar no cuentan.
/// </para>
/// <para>
/// Los conteos agrupan primero por empresa (una fila por <c>company_id</c>) y afuera suman, como los conteos de alertas
/// de las empresas; así la regla «toda consulta lleva company_id» (una prueba de arquitectura) lee la columna en cada
/// consulta. La suma de un conjunto vacío es nula: <c>coalesce</c> la deja en cero. Las horas se leen con
/// <see cref="ISqlDialect.Instant"/> y se toman como UTC.
/// </para>
/// </remarks>
internal sealed class PlatformMonitoringReads(IReadConnectionFactory connections, ISqlDialect dialect) : IPlatformMonitoringReads
{
    /// <summary>Falla de comunicación de una fila de <c>dian_submissions</c> (alias <c>s</c>).</summary>
    private const string Failure = "(s.http_status is null or (s.http_status >= 500 and s.dian_status_description is null))";

    public async Task<DianCallSummary> DianCallsAsync(DateTimeOffset since, CancellationToken ct)
    {
        var sql = $"""
            select coalesce(sum(a.calls), 0) as Calls, coalesce(sum(a.failures), 0) as Failures,
                   {dialect.Instant("max(a.last_answer)")} as LastAnswerAt, {dialect.Instant("max(a.last_failure)")} as LastFailureAt
            from (
                select s.company_id, count(*) as calls,
                       sum(case when {Failure} then 1 else 0 end) as failures,
                       max(case when {Failure} then null else s.finished_at end) as last_answer,
                       max(case when {Failure} then s.finished_at else null end) as last_failure
                from dian_submissions s
                where s.finished_at >= @Since
                group by s.company_id
            ) a
            """;
        await using var connection = await connections.OpenAsync(ct);
        var row = await connection.QuerySingleAsync<DianRow>(
            new CommandDefinition(sql, new { Since = since.ToUniversalTime() }, cancellationToken: ct));
        return new DianCallSummary((int)row.Calls, (int)row.Failures, Utc(row.LastAnswerAt), Utc(row.LastFailureAt));
    }

    public async Task<PlatformQueueSnapshot> QueueAsync(CancellationToken ct)
    {
        var outboxSql = $"""
            select coalesce(sum(a.pending), 0) as Pending, coalesce(sum(a.processing), 0) as Processing,
                   coalesce(sum(a.done), 0) as Done, coalesce(sum(a.failed), 0) as Failed,
                   {dialect.Instant("min(a.oldest_pending)")} as OldestPendingAt
            from (
                select o.company_id,
                       sum(case when o.status = {(int)OutboxStatus.Pending} then 1 else 0 end) as pending,
                       sum(case when o.status = {(int)OutboxStatus.Processing} then 1 else 0 end) as processing,
                       sum(case when o.status = {(int)OutboxStatus.Done} then 1 else 0 end) as done,
                       sum(case when o.status = {(int)OutboxStatus.Failed} then 1 else 0 end) as failed,
                       min(case when o.status = {(int)OutboxStatus.Pending} then o.created_at else null end) as oldest_pending
                from outbox_messages o
                group by o.company_id
            ) a
            """;
        var documentsSql = $"""
            select coalesce(sum(a.sent), 0) as Sent, coalesce(sum(a.unconfirmed), 0) as Unconfirmed
            from (
                select d.company_id,
                       sum(case when d.status = {(int)DocumentStatus.Sent} then 1 else 0 end) as sent,
                       sum(case when d.status = {(int)DocumentStatus.Unconfirmed} then 1 else 0 end) as unconfirmed
                from documents d
                where d.status in ({(int)DocumentStatus.Sent}, {(int)DocumentStatus.Unconfirmed})
                group by d.company_id
            ) a
            """;
        var batchesSql = $"""
            select coalesce(sum(a.queued), 0) as Queued, coalesce(sum(a.sent), 0) as Sent
            from (
                select b.company_id,
                       sum(case when b.status = {(int)DocumentBatchStatus.Queued} then 1 else 0 end) as queued,
                       sum(case when b.status = {(int)DocumentBatchStatus.Sent} then 1 else 0 end) as sent
                from document_batches b
                where b.status in ({(int)DocumentBatchStatus.Queued}, {(int)DocumentBatchStatus.Sent})
                group by b.company_id
            ) a
            """;
        await using var connection = await connections.OpenAsync(ct);
        var outbox = await connection.QuerySingleAsync<OutboxRow>(new CommandDefinition(outboxSql, cancellationToken: ct));
        var documents = await connection.QuerySingleAsync<DocumentQueueRow>(new CommandDefinition(documentsSql, cancellationToken: ct));
        var batches = await connection.QuerySingleAsync<BatchQueueRow>(new CommandDefinition(batchesSql, cancellationToken: ct));
        return new PlatformQueueSnapshot(
            (int)outbox.Pending, (int)outbox.Processing, (int)outbox.Done, (int)outbox.Failed, Utc(outbox.OldestPendingAt),
            (int)documents.Sent, (int)documents.Unconfirmed, (int)batches.Queued, (int)batches.Sent);
    }

    public async Task<IReadOnlyList<PlatformErrorRow>> OutboxErrorsAsync(int take, CancellationToken ct)
    {
        // Un mensaje hecho con last_error tuvo una falla que un reintento ya resolvió: no es un error vigente. La hora es
        // la de su cierre como fallido o, si sigue reintentando, la de su creación (la base no guarda cada intento).
        var sql = $"""
            select o.id as Id, o.company_id as CompanyId, c.name as CompanyName, c.identification_number as CompanyNit,
                   o.type as Type, o.last_error as Message, {dialect.Instant("coalesce(o.processed_at, o.created_at)")} as OccurredAt
            from outbox_messages o
            left join companies c on c.id = o.company_id
            where o.last_error is not null and o.status <> {(int)OutboxStatus.Done}
            order by coalesce(o.processed_at, o.created_at) desc, o.id desc {dialect.Paging("@Take")}
            """;
        await using var connection = await connections.OpenAsync(ct);
        var rows = await connection.QueryAsync<ErrorRow>(new CommandDefinition(sql, new { Take = take }, cancellationToken: ct));
        return rows.Select(row => row.ToError(PlatformErrorSource.Outbox, row.Type ?? "", documentNumber: null)).ToList();
    }

    public async Task<IReadOnlyList<PlatformErrorRow>> DocumentErrorsAsync(int take, CancellationToken ct)
    {
        // El último cambio del documento es su paso a rechazado o fallido: después de eso ya no cambia de estado.
        var sql = $"""
            select d.id as Id, d.company_id as CompanyId, c.name as CompanyName, c.identification_number as CompanyNit,
                   d.status as Status, d.dian_status_description as Message, d.full_number as DocumentNumber,
                   {dialect.Instant("d.updated_at")} as OccurredAt
            from documents d
            join companies c on c.id = d.company_id
            where d.status in ({(int)DocumentStatus.Rejected}, {(int)DocumentStatus.Failed})
            order by d.updated_at desc, d.id desc {dialect.Paging("@Take")}
            """;
        await using var connection = await connections.OpenAsync(ct);
        var rows = await connection.QueryAsync<ErrorRow>(new CommandDefinition(sql, new { Take = take }, cancellationToken: ct));
        return rows
            .Select(row => row.ToError(
                PlatformErrorSource.Document, row.Status == (int)DocumentStatus.Rejected ? "rejected" : "failed", row.DocumentNumber))
            .ToList();
    }

    /// <summary>Una hora leída de la base, guardada en UTC.</summary>
    private static DateTimeOffset? Utc(DateTime? value) =>
        value is { } instant ? new DateTimeOffset(DateTime.SpecifyKind(instant, DateTimeKind.Utc)) : null;

    private sealed class DianRow
    {
        public long Calls { get; init; }

        public long Failures { get; init; }

        public DateTime? LastAnswerAt { get; init; }

        public DateTime? LastFailureAt { get; init; }
    }

    private sealed class OutboxRow
    {
        public long Pending { get; init; }

        public long Processing { get; init; }

        public long Done { get; init; }

        public long Failed { get; init; }

        public DateTime? OldestPendingAt { get; init; }
    }

    private sealed class DocumentQueueRow
    {
        public long Sent { get; init; }

        public long Unconfirmed { get; init; }
    }

    private sealed class BatchQueueRow
    {
        public long Queued { get; init; }

        public long Sent { get; init; }
    }

    private sealed class ErrorRow
    {
        public Guid Id { get; init; }

        public Guid? CompanyId { get; init; }

        public string? CompanyName { get; init; }

        public string? CompanyNit { get; init; }

        public string? Type { get; init; }

        public int Status { get; init; }

        public string? Message { get; init; }

        public string? DocumentNumber { get; init; }

        public DateTime OccurredAt { get; init; }

        public PlatformErrorRow ToError(PlatformErrorSource source, string type, string? documentNumber) =>
            new(source, Id, Utc(OccurredAt)!.Value, CompanyId, CompanyName, CompanyNit, type, Message ?? "", documentNumber);
    }
}
