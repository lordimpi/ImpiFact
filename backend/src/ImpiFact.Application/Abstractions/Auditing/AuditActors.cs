namespace ImpiFact.Application.Abstractions.Auditing;

/// <summary>Quién queda como autor de un registro de auditoría.</summary>
public static class AuditActors
{
    /// <summary>
    /// El actor que dio el caso de uso o, si no dio ninguno, el de la solicitud: un usuario del panel con su id, una API
    /// key (de empresa o de plataforma) con el id de la llave, y el sistema o una solicitud anónima sin id.
    /// </summary>
    public static AuditActor Resolve(AuditActor? given, ITenantContext tenant, IRequestOrigin origin) =>
        given ?? tenant.Actor switch
        {
            ActorType.User => new AuditActor(ActorType.User, tenant.UserId),
            ActorType.ApiKey or ActorType.Platform => new AuditActor(tenant.Actor, origin.ApiKeyId),
            _ => new AuditActor(tenant.Actor, null),
        };
}
