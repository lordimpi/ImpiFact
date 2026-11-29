using System.Text.Json.Serialization;
using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Results;

namespace ImpiFact.Application.Features.Companies.ListPlatformCompanies;

/// <summary>
/// <c>GET /api/v1/platform/companies/alerts</c>: cuántas empresas hay y cuántas tienen cada alerta, para las tarjetas de
/// la pantalla de la plataforma. Operación de plataforma.
/// </summary>
/// <param name="Search">La misma búsqueda del listado: texto que contiene el NIT o la razón social.</param>
public sealed record CountPlatformCompanyAlertsQuery(string? Search) : ICompanyOptional;

/// <summary>Empresas que cumplen la búsqueda y cuántas de ellas tienen cada alerta (una empresa cuenta en varias).</summary>
public sealed record PlatformCompanyAlertCountsResponse
{
    /// <summary>Empresas que cumplen la búsqueda, con alertas o sin ellas.</summary>
    [JsonPropertyName("total")]
    public int Total { get; init; }

    [JsonPropertyName("certificate_expired")]
    public int CertificateExpired { get; init; }

    [JsonPropertyName("certificate_expiring")]
    public int CertificateExpiring { get; init; }

    [JsonPropertyName("no_certificate")]
    public int NoCertificate { get; init; }

    [JsonPropertyName("incomplete_setup")]
    public int IncompleteSetup { get; init; }

    [JsonPropertyName("resolution_alert")]
    public int ResolutionAlert { get; init; }
}

internal sealed class CountPlatformCompanyAlertsValidator : AbstractValidator<CountPlatformCompanyAlertsQuery>
{
    public CountPlatformCompanyAlertsValidator() => RuleFor(query => query.Search).ValidSearch();
}

/// <summary>Una sola consulta cuenta todas las alertas, con las mismas condiciones del listado.</summary>
internal sealed class CountPlatformCompanyAlertsHandler(IPlatformCompanyReads companies, ITenantContext tenant, IClock clock)
    : IHandler<CountPlatformCompanyAlertsQuery, PlatformCompanyAlertCountsResponse>
{
    public async Task<Result<PlatformCompanyAlertCountsResponse>> HandleAsync(CountPlatformCompanyAlertsQuery request, CancellationToken ct)
    {
        if (!PlatformCompanyAlerts.IsPlatform(tenant))
        {
            return PlatformCompanyAlerts.PlatformOnly;
        }

        var counts = await companies.CountAlertsAsync(PlatformCompanyAlerts.Search(request.Search), PlatformCompanyAlerts.Dates(clock.UtcNow), ct);
        return new PlatformCompanyAlertCountsResponse
        {
            Total = counts.Total,
            CertificateExpired = counts.CertificateExpired,
            CertificateExpiring = counts.CertificateExpiring,
            NoCertificate = counts.NoCertificate,
            IncompleteSetup = counts.IncompleteSetup,
            ResolutionAlert = counts.ResolutionAlert,
        };
    }
}
