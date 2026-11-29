using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Abstractions.Notifications;
using ImpiFact.Application.Abstractions.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ImpiFact.Infrastructure.Platform;

public static class PlatformServiceCollectionExtensions
{
    /// <summary>
    /// Registra los adaptadores del módulo Platform: la bandeja de salida (outbox), los avisos del panel, las lecturas del
    /// monitoreo y el visor de auditoría de la plataforma.
    /// </summary>
    public static IServiceCollection AddPlatform(this IServiceCollection services)
    {
        services.TryAddScoped<IOutbox, EfOutbox>();
        services.TryAddScoped<ICompanyNotifications, EfCompanyNotifications>();
        services.TryAddScoped<IPlatformMonitoringReads, PlatformMonitoringReads>();
        services.TryAddScoped<IPlatformAuditLogReads, PlatformAuditLogReads>();
        return services;
    }
}
