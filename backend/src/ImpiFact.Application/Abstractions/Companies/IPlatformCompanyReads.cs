namespace ImpiFact.Application.Abstractions.Companies;

/// <summary>
/// Listado de todas las empresas para la pantalla de la plataforma (<c>/plataforma/empresas</c>), con el nombre del
/// plan vigente de cada una y sus alertas. El plan vive en el módulo Billing (<c>company_plans</c>, <c>plans</c>) y el
/// próximo número de cada resolución en Documents (<c>numbering_sequences</c>), por eso el módulo Company lo pide por
/// este puerto. Solo lo usa la plataforma: no filtra por empresa.
/// </summary>
/// <remarks>
/// Las alertas se calculan en la misma consulta del listado, para que el filtro por alerta conserve el paginado por
/// cursor. Las fechas de corte las calcula la aplicación (<see cref="PlatformCompanyAlertDates"/>).
/// </remarks>
public interface IPlatformCompanyReads
{
    /// <summary>
    /// Empresas ordenadas por razón social en minúsculas y luego por id, después de <see cref="PlatformCompanyFilter.After"/>.
    /// </summary>
    Task<IReadOnlyList<PlatformCompanyRow>> ListAsync(PlatformCompanyFilter filter, CancellationToken ct);

    /// <summary>Cuántas empresas hay con la búsqueda <paramref name="search"/> y cuántas tienen cada alerta.</summary>
    /// <param name="search">Texto que contiene el NIT o la razón social, sin distinguir mayúsculas; nulo para no filtrar.</param>
    Task<PlatformCompanyAlertCounts> CountAlertsAsync(string? search, PlatformCompanyAlertDates dates, CancellationToken ct);
}

/// <summary>Alertas de una empresa en la pantalla de la plataforma, en el orden fijo en que se muestran.</summary>
public enum PlatformCompanyAlert
{
    /// <summary>El certificado activo ya venció (<c>not_after</c> no es posterior a ahora).</summary>
    CertificateExpired,

    /// <summary>El certificado activo vence en 30 días o menos del calendario de Colombia y todavía no venció.</summary>
    CertificateExpiring,

    /// <summary>No hay certificado activo.</summary>
    NoCertificate,

    /// <summary>
    /// Falta el software de factura en el ambiente actual de la familia de la factura, o no hay resolución activa de
    /// factura (tipo 1) en ese ambiente.
    /// </summary>
    IncompleteSetup,

    /// <summary>Alguna resolución activa está por agotarse, por vencer o vencida (<c>ResolutionAlertRule</c>).</summary>
    ResolutionAlert,
}

/// <summary>Fechas de corte de las alertas, calculadas por la aplicación en el calendario de Colombia.</summary>
/// <param name="Now">Ahora: un certificado con <c>not_after</c> hasta este instante está vencido.</param>
/// <param name="CertificateExpiringBefore">
/// Inicio (en Colombia) del día siguiente al último día del aviso: un certificado que vence antes de este instante vence
/// en 30 días o menos.
/// </param>
/// <param name="ResolutionExpiringBefore">Hoy más 30 días: una resolución cuya vigencia termina antes está por vencer.</param>
public sealed record PlatformCompanyAlertDates(DateTimeOffset Now, DateTimeOffset CertificateExpiringBefore, DateOnly ResolutionExpiringBefore);

/// <summary>Posición de una empresa en el orden del listado: la razón social en minúsculas (como la ordena la base) y el id.</summary>
public readonly record struct PlatformCompanyPosition(string SortName, Guid Id);

/// <summary>Una página pedida al listado de empresas.</summary>
/// <param name="Search">Texto que contiene el NIT o la razón social, sin distinguir mayúsculas; nulo para no filtrar.</param>
/// <param name="After">Última empresa de la página anterior; nula para la primera página.</param>
/// <param name="Take">Máximo de filas que devuelve la consulta.</param>
/// <param name="Dates">Fechas de corte de las alertas.</param>
/// <param name="Alert">Solo las empresas con esta alerta; nula para no filtrar.</param>
public sealed record PlatformCompanyFilter(
    string? Search, PlatformCompanyPosition? After, int Take, PlatformCompanyAlertDates Dates, PlatformCompanyAlert? Alert = null);

/// <summary>Una empresa del listado de la plataforma.</summary>
/// <param name="SortName">Razón social en minúsculas, tal como la ordenó la base; sirve para el cursor.</param>
/// <param name="Nit">NIT (número de identificación tributaria) sin dígito de verificación.</param>
/// <param name="PlanId">Plan contratado activo más reciente; nulo si no tiene.</param>
/// <param name="Alerts">Alertas de la empresa en el orden de <see cref="PlatformCompanyAlert"/>.</param>
public sealed record PlatformCompanyRow(
    Guid Id,
    string Name,
    string SortName,
    string Nit,
    string Dv,
    string Email,
    bool IsActive,
    int? PlanId,
    string? PlanName,
    IReadOnlyList<PlatformCompanyAlert> Alerts);

/// <summary>Empresas que cumplen la búsqueda (<see cref="Total"/>) y cuántas de ellas tienen cada alerta.</summary>
public sealed record PlatformCompanyAlertCounts(
    int Total, int CertificateExpired, int CertificateExpiring, int NoCertificate, int IncompleteSetup, int ResolutionAlert);
