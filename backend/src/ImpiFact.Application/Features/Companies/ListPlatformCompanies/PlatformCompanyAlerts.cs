using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Maintenance;
using ImpiFact.Application.Abstractions.Results;

namespace ImpiFact.Application.Features.Companies.ListPlatformCompanies;

/// <summary>
/// Alertas de las empresas en la pantalla de la plataforma: su nombre en la API, su texto en las exportaciones y las
/// fechas de corte con que las calcula la consulta (fase 7b, T1a).
/// </summary>
internal static class PlatformCompanyAlerts
{
    /// <summary>
    /// Un certificado está por vencer si le quedan estos días o menos: el primer aviso de <c>CertificateExpiryWatcher</c>
    /// (que vive en otro módulo; una prueba revisa que coincidan).
    /// </summary>
    public const int CertificateExpiringDays = 30;

    /// <summary>Nombre de cada alerta en la API, en el orden fijo de <see cref="PlatformCompanyAlert"/>.</summary>
    public static readonly IReadOnlyDictionary<PlatformCompanyAlert, string> Names = new Dictionary<PlatformCompanyAlert, string>
    {
        [PlatformCompanyAlert.CertificateExpired] = "certificate_expired",
        [PlatformCompanyAlert.CertificateExpiring] = "certificate_expiring",
        [PlatformCompanyAlert.NoCertificate] = "no_certificate",
        [PlatformCompanyAlert.IncompleteSetup] = "incomplete_setup",
        [PlatformCompanyAlert.ResolutionAlert] = "resolution_alert",
    };

    /// <summary>Texto de cada alerta en las exportaciones, en español de Colombia.</summary>
    public static readonly IReadOnlyDictionary<PlatformCompanyAlert, string> Labels = new Dictionary<PlatformCompanyAlert, string>
    {
        [PlatformCompanyAlert.CertificateExpired] = "Certificado vencido",
        [PlatformCompanyAlert.CertificateExpiring] = "Certificado por vencer",
        [PlatformCompanyAlert.NoCertificate] = "Sin certificado",
        [PlatformCompanyAlert.IncompleteSetup] = "Configuración incompleta",
        [PlatformCompanyAlert.ResolutionAlert] = "Resolución por agotar o vencer",
    };

    /// <summary>El mismo código que el alta reservada a la plataforma, con el texto de estas consultas.</summary>
    public static readonly Error PlatformOnly =
        new(CompanyErrors.PlatformOnly.Code, "Solo la plataforma puede ver todas las empresas.", ErrorType.Forbidden);

    /// <summary>La alerta con ese nombre (sí distingue mayúsculas); nula si el texto no es una alerta.</summary>
    public static PlatformCompanyAlert? Parse(string? name) =>
        Names.Where(entry => entry.Value == name).Select(entry => (PlatformCompanyAlert?)entry.Key).FirstOrDefault();

    /// <summary>
    /// Fechas de corte en el calendario de Colombia: el certificado vence en 30 días o menos si su día de vencimiento es
    /// a más tardar hoy + 30 (antes del inicio del día hoy + 31), y la resolución está por vencer si su vigencia termina
    /// antes de hoy + 30 (la regla de <see cref="ResolutionAlertRule"/>).
    /// </summary>
    public static PlatformCompanyAlertDates Dates(DateTimeOffset now)
    {
        var today = CertificateDays.ColombiaDate(now);
        return new PlatformCompanyAlertDates(
            now,
            CertificateDays.StartOfColombiaDay(today.AddDays(CertificateExpiringDays + 1)),
            today.AddDays(ResolutionAlertRule.ValidityDays));
    }

    /// <summary>
    /// Las políticas de la API ya exigen <c>platform:*</c> sin empresa; aquí se confirma otra vez, por si una credencial
    /// de empresa llegara hasta el caso de uso.
    /// </summary>
    public static bool IsPlatform(ITenantContext tenant) =>
        tenant.CompanyId is null
        && (tenant.Actor is ActorType.Platform or ActorType.System
            || (tenant.Actor == ActorType.User && tenant.Scopes.Contains(ApiScopes.Platform)));

    /// <summary>La búsqueda sin espacios alrededor; nula si viene vacía.</summary>
    public static string? Search(string? search) => string.IsNullOrWhiteSpace(search) ? null : search.Trim();

    /// <summary>Reglas del texto de búsqueda, comunes al listado, los conteos y las exportaciones.</summary>
    public static void ValidSearch<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule
            .MaximumLength(ListPlatformCompaniesValidator.MaxSearchLength)
            .WithMessage(PhpMessages.MaxLength("search", ListPlatformCompaniesValidator.MaxSearchLength))
            // Un carácter de control (por ejemplo U+0000) haría fallar el parámetro en PostgreSQL.
            .Must(search => search is null || !search.Any(char.IsControl)).WithMessage(PhpMessages.Exists("search"))
            .OverridePropertyName("search");

    /// <summary>La alerta falta, viene vacía o es uno de los cinco nombres de <see cref="Names"/>.</summary>
    public static void ValidAlert<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule
            .Must(alert => string.IsNullOrEmpty(alert) || Parse(alert) is not null).WithMessage(PhpMessages.Exists("alert"))
            .OverridePropertyName("alert");
}
