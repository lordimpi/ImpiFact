using System.Text;
using Dapper;
using ImpiFact.Application.Abstractions.Persistence;
using ImpiFact.Application.Abstractions.Platform;
using ImpiFact.Domain.Common;
using ImpiFact.Infrastructure.Persistence;

namespace ImpiFact.Infrastructure.Platform;

/// <summary>
/// Visor de auditoría de la plataforma con Dapper (una librería que ejecuta SQL escrito a mano) sobre
/// <c>audit_logs</c>, con el nombre y el NIT de la empresa de cada registro. Es de la plataforma y cruza todas las
/// empresas a propósito: la condición sobre <c>company_id</c> es la unión con <c>companies</c>, no un filtro por tenant.
/// </summary>
/// <remarks>
/// <para>
/// Ordena por <c>id</c> descendente (la llave que genera la base, en el orden de escritura) y pagina por clave, sin
/// OFFSET, con la llave primaria. Los filtros no tienen índice propio (la tabla tiene <c>(company_id, created_at)</c> y
/// <c>(entity_type, entity_id)</c>): la consulta recorre la llave primaria de la más nueva hacia atrás hasta llenar la
/// página. Si la tabla crece tanto que un filtro poco común se vuelve lento, se agrega un índice con su migración.
/// </para>
/// <para>
/// La acción y el tipo de entidad se comparan en minúsculas en los dos lados, para que los tres motores respondan
/// igual sin importar la intercalación de cada uno. El rango de fechas llega como instantes UTC calculados por la
/// aplicación: ningún motor calcula fechas. <c>changes</c> se lee como texto JSON y la aplicación lo enmascara.
/// </para>
/// </remarks>
internal sealed class PlatformAuditLogReads(IReadConnectionFactory connections, ISqlDialect dialect) : IPlatformAuditLogReads
{
    public async Task<IReadOnlyList<PlatformAuditLogRow>> ListAsync(PlatformAuditLogFilter filter, CancellationToken ct)
    {
        var parameters = new DynamicParameters();
        parameters.Add("Take", filter.Take);
        var sql = new StringBuilder($"""
            select a.id as Id, {dialect.Instant("a.created_at")} as CreatedAt, a.company_id as CompanyId, c.name as CompanyName,
                   c.identification_number as CompanyNit, c.dv as CompanyDv, a.actor_type as ActorType, a.actor_id as ActorId,
                   a.action as ActionName, a.entity_type as EntityType, a.entity_id as EntityId, a.correlation_id as CorrelationId,
                   a.ip as Ip, a.user_agent as UserAgent, a.changes as Changes
            from audit_logs a
            left join companies c on c.id = a.company_id
            where 1 = 1
            """);
        if (filter.CompanyNit is { } nit)
        {
            sql.Append(" and c.identification_number = @CompanyNit");
            parameters.Add("CompanyNit", nit);
        }

        if (filter.Action is { } action)
        {
            sql.Append(" and lower(a.action) = lower(@ActionName)");
            parameters.Add("ActionName", action);
        }

        if (filter.EntityType is { } entityType)
        {
            sql.Append(" and lower(a.entity_type) = lower(@EntityType)");
            parameters.Add("EntityType", entityType);
        }

        if (filter.ActorType is { } actorType)
        {
            sql.Append(" and a.actor_type = @ActorType");
            parameters.Add("ActorType", (short)actorType);
        }

        // Los instantes van en UTC (PostgreSQL no acepta otro desfase en timestamptz).
        if (filter.CreatedFrom is { } from)
        {
            sql.Append(" and a.created_at >= @CreatedFrom");
            parameters.Add("CreatedFrom", from.ToUniversalTime());
        }

        if (filter.CreatedUntil is { } until)
        {
            sql.Append(" and a.created_at < @CreatedUntil");
            parameters.Add("CreatedUntil", until.ToUniversalTime());
        }

        if (filter.BeforeId is { } before)
        {
            sql.Append(" and a.id < @BeforeId");
            parameters.Add("BeforeId", before);
        }

        sql.Append($" order by a.id desc {dialect.Paging("@Take")}");
        await using var connection = await connections.OpenAsync(ct);
        var rows = await connection.QueryAsync<Row>(new CommandDefinition(sql.ToString(), parameters, cancellationToken: ct));
        return rows
            .Select(row => new PlatformAuditLogRow(
                row.Id, new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc)), row.CompanyId, row.CompanyName,
                row.CompanyNit, row.CompanyDv, (ActorKind)row.ActorType, row.ActorId, row.ActionName, row.EntityType, row.EntityId,
                row.CorrelationId, row.Ip, row.UserAgent, row.Changes))
            .ToList();
    }

    // Fila tal como la devuelve el SQL; el instante llega como DateTime en UTC (ver ISqlDialect.Instant).
    private sealed class Row
    {
        public long Id { get; init; }

        public DateTime CreatedAt { get; init; }

        public Guid? CompanyId { get; init; }

        public string? CompanyName { get; init; }

        public string? CompanyNit { get; init; }

        public string? CompanyDv { get; init; }

        public short ActorType { get; init; }

        public Guid? ActorId { get; init; }

        public string ActionName { get; init; } = "";

        public string EntityType { get; init; } = "";

        public string? EntityId { get; init; }

        public string? CorrelationId { get; init; }

        public string? Ip { get; init; }

        public string? UserAgent { get; init; }

        public string? Changes { get; init; }
    }
}
