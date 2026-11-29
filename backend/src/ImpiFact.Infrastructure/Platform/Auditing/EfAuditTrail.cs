using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Platform;
using ImpiFact.Infrastructure.Persistence;

namespace ImpiFact.Infrastructure.Platform.Auditing;

/// <summary>
/// Rastro de auditoría sobre EF Core (Entity Framework, el mapeador de objetos a tablas). <see cref="Record"/> agrega la
/// fila de <c>audit_logs</c> al contexto de la solicitud, así el decorador de transacción la guarda y la confirma junto con
/// el cambio, o la descarta si se revierte (como la bandeja de salida). <see cref="RecordDetached"/> arma la fila igual,
/// con los datos de la solicitud de este momento, y la deja en la cola de <see cref="AuditWriteQueue"/>, que la guarda en
/// segundo plano con su propio contexto.
/// </summary>
/// <remarks>
/// <c>audit_logs</c> no es una tabla de empresa (no lleva el filtro ni la guardia de escritura por empresa): un usuario
/// que cierra sesión sin empresa activa, o la plataforma, registran igual.
/// </remarks>
internal sealed class EfAuditTrail(
    ImpiFactDbContext db, ITenantContext tenant, IRequestOrigin origin, IClock clock, AuditWriteQueue queue) : IAuditTrail
{
    /// <summary>Largos de las columnas (<c>AuditLogConfiguration</c>): lo que viene de la solicitud se recorta.</summary>
    private const int IpLength = 45;

    private const int UserAgentLength = 300;

    private const int CorrelationLength = 64;

    public void Record(AuditEntry entry) => db.Set<AuditLog>().Add(Build(entry));

    public void RecordDetached(AuditEntry entry) => queue.Enqueue(Build(entry));

    private AuditLog Build(AuditEntry entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Action);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.EntityType);
        var actor = AuditActors.Resolve(entry.Actor, tenant, origin);
        return new AuditLog
        {
            CompanyId = entry.CompanyId,
            ActorType = Kind(actor.Type),
            ActorId = actor.Id,
            Action = entry.Action,
            EntityType = entry.EntityType,
            EntityId = entry.EntityId,
            CorrelationId = Cut(origin.CorrelationId, CorrelationLength),
            Ip = Cut(origin.Ip, IpLength),
            UserAgent = Cut(origin.UserAgent, UserAgentLength),
            Changes = entry.Changes is { } changes ? AuditChanges.WithoutSecrets(changes) : null,
            CreatedAt = clock.UtcNow,
        };
    }

    private static ActorKind Kind(ActorType type) => type switch
    {
        ActorType.User => ActorKind.User,
        ActorType.ApiKey => ActorKind.ApiKey,
        ActorType.Platform => ActorKind.Platform,
        ActorType.System => ActorKind.System,
        _ => ActorKind.Anonymous,
    };

    private static string? Cut(string? value, int length) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= length ? value : value[..length];
}

/// <summary>De dónde llega la solicitud cuando no hay solicitud HTTP (Worker, Migrator): todo nulo.</summary>
internal sealed class NoRequestOrigin : IRequestOrigin
{
    public string? CorrelationId => null;

    public string? Ip => null;

    public string? UserAgent => null;

    public Guid? ApiKeyId => null;
}
