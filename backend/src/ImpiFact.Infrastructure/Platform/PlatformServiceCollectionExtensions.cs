using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Abstractions.Notifications;
using ImpiFact.Application.Abstractions.Platform;
using ImpiFact.Infrastructure.Platform.Auditing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ImpiFact.Infrastructure.Platform;

public static class PlatformServiceCollectionExtensions
{
    /// <summary>
    /// Registra los adaptadores del módulo Platform: la bandeja de salida (outbox), los avisos del panel, las lecturas del
    /// monitoreo, el visor de auditoría de la plataforma y el rastro de auditoría que lo llena. El origen de la solicitud
    /// queda nulo por defecto (Worker, Migrator); la API lo reemplaza por el de la solicitud HTTP.
    /// </summary>
    public static IServiceCollection AddPlatform(this IServiceCollection services)
    {
        services.TryAddScoped<IOutbox, EfOutbox>();
        services.TryAddScoped<ICompanyNotifications, EfCompanyNotifications>();
        services.TryAddScoped<IPlatformMonitoringReads, PlatformMonitoringReads>();
        services.TryAddScoped<IPlatformAuditLogReads, PlatformAuditLogReads>();
        services.TryAddScoped<IAuditTrail, EfAuditTrail>();
        services.TryAddScoped<IRequestOrigin, NoRequestOrigin>();
        services.TryAddSingleton<AuditWriteQueue>();
        services.AddHostedService<AuditWriter>();
        return services;
    }
}
