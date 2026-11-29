using System.Text;
using Dapper;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Persistence;
using ImpiFact.Domain.Catalog;
using ImpiFact.Domain.Common;
using ImpiFact.Infrastructure.Masters;
using ImpiFact.Infrastructure.Persistence;

namespace ImpiFact.Infrastructure.Companies;

/// <summary>
/// Listado de empresas de la plataforma con Dapper (una librería que ejecuta SQL escrito a mano). <c>companies</c> no
/// tiene <c>company_id</c>: es la tabla de las empresas, y este listado es de la plataforma, que las ve todas. El plan
/// vigente es el contratado activo más reciente, la misma elección de <c>EfPlanStore.FindCurrentAsync</c>, buscado con
/// el índice <c>ix_company_plans_company_id_is_active</c>.
/// </summary>
/// <remarks>
/// <para>
/// Ordena por <c>lower(name)</c> y luego por id para que mayúsculas y minúsculas no separen las empresas; el cursor
/// guarda ese mismo valor, calculado por la base. La búsqueda no distingue mayúsculas y escapa los comodines del texto.
/// El SQL es común a los tres motores; la búsqueda, el plan vigente (una subconsulta por empresa), el límite y los
/// booleanos los pone el dialecto del motor (<see cref="ISqlDialect"/>).
/// </para>
/// <para>
/// Cada alerta es una condición con subconsultas por empresa (<c>exists</c>), la misma en la lista del <c>select</c>, en
/// el filtro y en los conteos. Las fechas de corte llegan como parámetros (<c>@Now</c>, <c>@CertificateHorizon</c>,
/// <c>@ResolutionHorizon</c>): ningún motor calcula fechas.
/// </para>
/// </remarks>
internal sealed class PlatformCompanyReads(IReadConnectionFactory connections, ISqlDialect dialect) : IPlatformCompanyReads
{
    /// <summary>Tipo de documento de la factura de venta (catálogo <c>type_documents</c>).</summary>
    private const int InvoiceType = 1;

    /// <summary>Familia de la factura y sus notas, como se guarda en <c>document_kind</c>.</summary>
    private const int InvoiceKind = (int)DocumentKind.Invoice;

    public async Task<IReadOnlyList<PlatformCompanyRow>> ListAsync(PlatformCompanyFilter filter, CancellationToken ct)
    {
        var parameters = DateParameters(filter.Dates);
        parameters.Add("Take", filter.Take);
        var alerts = Alerts();
        // El plan vigente va en la misma cadena que la consulta para que la regla «toda consulta lleva company_id» (una
        // prueba de arquitectura) lea la condición de la subconsulta.
        var sql = new StringBuilder($"""
            select c.id as Id, c.name as Name, lower(c.name) as SortName, c.identification_number as Nit, c.dv as Dv,
                   c.email as Email, c.is_active as IsActive, p.id as PlanId, p.name as PlanName,
                   {string.Join(", ", alerts.Select(alert => $"case when {alert.Value} then 1 else 0 end as {alert.Key}"))}
            from companies c
            {dialect.OuterApply(
                $"select cp.plan_id from company_plans cp where cp.company_id = c.id and cp.is_active = {dialect.Bool(true)} " +
                $"order by cp.starts_at desc, cp.id desc {dialect.Paging("1")}",
                "current_plan")}
            left join plans p on p.id = current_plan.plan_id
            where 1 = 1
            """);
        AppendSearch(sql, parameters, filter.Search);
        if (filter.Alert is { } alert)
        {
            sql.Append(" and ").Append(alerts[alert]);
        }

        if (filter.After is { } after)
        {
            MasterSql.AppendAfter(sql, "lower(c.name)", "c.id", ">", "@AfterName", "@AfterId");
            parameters.Add("AfterName", after.SortName);
            parameters.Add("AfterId", after.Id);
        }

        sql.Append($" order by lower(c.name), c.id {dialect.Paging("@Take")}");
        await using var connection = await connections.OpenAsync(ct);
        var rows = await connection.QueryAsync<Row>(new CommandDefinition(sql.ToString(), parameters, cancellationToken: ct));
        return rows
            .Select(row => new PlatformCompanyRow(
                row.Id, row.Name, row.SortName, row.Nit, row.Dv, row.Email, row.IsActive, row.PlanId, row.PlanName, row.Alerts()))
            .ToList();
    }

    public async Task<PlatformCompanyAlertCounts> CountAlertsAsync(string? search, PlatformCompanyAlertDates dates, CancellationToken ct)
    {
        var parameters = DateParameters(dates);
        var alerts = Alerts();
        // Una fila por empresa (su id es la empresa, por eso se llama company_id, como lee la regla «toda consulta lleva
        // company_id») con un 1 por cada alerta; afuera se cuentan. La suma de un conjunto vacío es nula: coalesce la
        // deja en cero.
        var sql = new StringBuilder($"""
            select c.id as company_id,
                   {string.Join(", ", alerts.Select(alert => $"case when {alert.Value} then 1 else 0 end as {alert.Key}"))}
            from companies c
            where 1 = 1
            """);
        AppendSearch(sql, parameters, search);
        sql.Insert(0, $"select count(*) as Total, {string.Join(", ", alerts.Keys.Select(alert => $"coalesce(sum(a.{alert}), 0) as {alert}"))} from (");
        sql.Append(") a");
        await using var connection = await connections.OpenAsync(ct);
        var counts = await connection.QuerySingleAsync<Counts>(new CommandDefinition(sql.ToString(), parameters, cancellationToken: ct));
        return new PlatformCompanyAlertCounts(
            (int)counts.Total, (int)counts.CertificateExpired, (int)counts.CertificateExpiring, (int)counts.NoCertificate,
            (int)counts.IncompleteSetup, (int)counts.ResolutionAlert);
    }

    private static DynamicParameters DateParameters(PlatformCompanyAlertDates dates)
    {
        var parameters = new DynamicParameters();
        // Los instantes van en UTC (PostgreSQL no acepta otro desfase en timestamptz); el día va como fecha sin hora.
        parameters.Add("Now", dates.Now.ToUniversalTime());
        parameters.Add("CertificateHorizon", dates.CertificateExpiringBefore.ToUniversalTime());
        parameters.Add("ResolutionHorizon", dates.ResolutionExpiringBefore.ToDateTime(TimeOnly.MinValue));
        return parameters;
    }

    private void AppendSearch(StringBuilder sql, DynamicParameters parameters, string? search)
    {
        if (search is not null)
        {
            sql.Append($" and ({dialect.LikeIgnoreCase("c.identification_number", "@Pattern")} or {dialect.LikeIgnoreCase("c.name", "@Pattern")})");
            parameters.Add("Pattern", MasterSql.ContainsPattern(search));
        }
    }

    /// <summary>
    /// La condición de cada alerta sobre la empresa <c>c</c>, con el nombre de su columna, en el orden de
    /// <see cref="PlatformCompanyAlert"/>.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Certificado: hay un solo certificado activo por empresa (<c>ux_certificates_active</c>).</item>
    /// <item>Configuración: el ambiente actual de la factura es el de su fila en <c>company_environments</c>, o
    /// habilitación si no la tiene (el mismo criterio de <c>GetCompanySetupStatusHandler</c>).</item>
    /// <item>Resolución: <c>ResolutionAlertRule</c> en SQL. El próximo número es el del consecutivo
    /// (<c>numbering_sequences</c>, clave <c>R:</c> más el id), nunca por debajo del inicio del rango;
    /// quedan <c>range_to - próximo + 1</c> y son pocos si <c>quedan * 100 &lt; total * 10</c>. Si quedan menos de cero,
    /// la comparación da lo mismo que con cero. Por vencer (o vencida) si <c>valid_to</c> es anterior a hoy + 30.
    /// <c>concat</c> convierte el id a texto en los tres motores; SQL Server lo da en mayúsculas y la clave guardada va
    /// en minúsculas, por eso se comparan las dos en minúsculas (la búsqueda sigue usando el índice por empresa).</item>
    /// </list>
    /// </remarks>
    private Dictionary<PlatformCompanyAlert, string> Alerts()
    {
        var active = dialect.Bool(true);
        var activeCertificate = $"select 1 from certificates ce where ce.company_id = c.id and ce.is_active = {active}";
        var invoiceEnvironment =
            $"coalesce((select ev.type_environment_id from company_environments ev where ev.company_id = c.id " +
            $"and ev.document_kind = {InvoiceKind}), {TypeEnvironment.Habilitation})";
        var resolutionAlert = $"""
            exists (select 1 from resolutions ra
                left join numbering_sequences ns on ns.company_id = ra.company_id and lower(ns.scope_key) = lower(concat('R:', ra.id))
                where ra.company_id = c.id and ra.is_active = {active}
                and (ra.valid_to < @ResolutionHorizon
                    or (ra.range_to - (case when ns.next_number is null or ns.next_number < ra.range_from then ra.range_from else ns.next_number end) + 1) * 100
                        < (ra.range_to - ra.range_from + 1) * 10))
            """;
        return new Dictionary<PlatformCompanyAlert, string>
        {
            [PlatformCompanyAlert.CertificateExpired] = $"exists ({activeCertificate} and ce.not_after <= @Now)",
            [PlatformCompanyAlert.CertificateExpiring] = $"exists ({activeCertificate} and ce.not_after > @Now and ce.not_after < @CertificateHorizon)",
            [PlatformCompanyAlert.NoCertificate] = $"not exists ({activeCertificate})",
            [PlatformCompanyAlert.IncompleteSetup] =
                $"(not exists (select 1 from company_software cs where cs.company_id = c.id and cs.document_kind = {InvoiceKind} " +
                $"and cs.type_environment_id = {invoiceEnvironment}) " +
                $"or not exists (select 1 from resolutions ri where ri.company_id = c.id and ri.document_type_id = {InvoiceType} " +
                $"and ri.type_environment_id = {invoiceEnvironment} and ri.is_active = {active}))",
            [PlatformCompanyAlert.ResolutionAlert] = resolutionAlert,
        };
    }

    private sealed class Row
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = "";

        public string SortName { get; init; } = "";

        public string Nit { get; init; } = "";

        public string Dv { get; init; } = "";

        public string Email { get; init; } = "";

        public bool IsActive { get; init; }

        public int? PlanId { get; init; }

        public string? PlanName { get; init; }

        public long CertificateExpired { get; init; }

        public long CertificateExpiring { get; init; }

        public long NoCertificate { get; init; }

        public long IncompleteSetup { get; init; }

        public long ResolutionAlert { get; init; }

        public IReadOnlyList<PlatformCompanyAlert> Alerts() =>
        [
            .. new (long Flag, PlatformCompanyAlert Alert)[]
            {
                (CertificateExpired, PlatformCompanyAlert.CertificateExpired),
                (CertificateExpiring, PlatformCompanyAlert.CertificateExpiring),
                (NoCertificate, PlatformCompanyAlert.NoCertificate),
                (IncompleteSetup, PlatformCompanyAlert.IncompleteSetup),
                (ResolutionAlert, PlatformCompanyAlert.ResolutionAlert),
            }.Where(entry => entry.Flag != 0).Select(entry => entry.Alert),
        ];
    }

    /// <summary>Los motores dan el conteo y las sumas en tipos distintos (entero, bigint o decimal); Dapper los convierte.</summary>
    private sealed class Counts
    {
        public long Total { get; init; }

        public long CertificateExpired { get; init; }

        public long CertificateExpiring { get; init; }

        public long NoCertificate { get; init; }

        public long IncompleteSetup { get; init; }

        public long ResolutionAlert { get; init; }
    }
}
