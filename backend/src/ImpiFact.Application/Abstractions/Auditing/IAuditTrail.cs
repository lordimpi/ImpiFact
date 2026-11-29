using System.Text.Json.Nodes;

namespace ImpiFact.Application.Abstractions.Auditing;

/// <summary>
/// Rastro de auditoría de las acciones sensibles (fase 7b, T3b, S3.4): inicios y cierres de sesión, datos de la empresa,
/// software y PIN, certificado, resoluciones, ambiente, usuarios y roles, llaves de API, planes y activar o desactivar
/// empresas. Cada registro es una fila de <c>audit_logs</c>, que el visor de la plataforma muestra. Los documentos quedan
/// afuera: ya tienen su propio historial de estados y eventos.
/// </summary>
/// <remarks>
/// <para>
/// Quien hace la acción, la IP, el navegador y la correlación salen del contexto de la solicitud
/// (<see cref="ITenantContext"/> y <see cref="IRequestOrigin"/>); el caso de uso solo dice qué pasó y sobre qué.
/// </para>
/// <para>
/// <see cref="AuditEntry.Changes"/> nunca lleva secretos: ni PIN, contraseñas, certificados, llaves, hashes ni tokens.
/// Lleva nombres de campos y valores que no son sensibles; para un secreto que cambió, solo una marca como
/// <c>pin_changed: true</c>. Aun así, el registro reemplaza por <c>***</c> todo valor cuyo nombre nombre un secreto
/// (<see cref="AuditChanges.WithoutSecrets"/>), y el visor lo vuelve a enmascarar al leer.
/// </para>
/// </remarks>
public interface IAuditTrail
{
    /// <summary>
    /// Agrega el registro a la unidad de trabajo del comando: se guarda en la misma transacción que el cambio y, si el
    /// comando falla o se revierte, tampoco queda.
    /// </summary>
    void Record(AuditEntry entry);

    /// <summary>
    /// Guarda el registro aparte, fuera de la transacción del comando y sin que la solicitud lo espere: queda aunque el
    /// comando responda un error y se revierta. Es para los intentos rechazados que deben quedar, como un inicio de
    /// sesión fallido; no esperar la escritura mantiene igual el tiempo de respuesta, exista o no el correo.
    /// </summary>
    void RecordDetached(AuditEntry entry);
}

/// <summary>Un registro de auditoría, tal como lo arma el caso de uso.</summary>
/// <param name="Action">Nombre estable de la acción (ver <see cref="AuditActions"/>).</param>
/// <param name="EntityType">Tipo de lo que cambió (ver <see cref="AuditEntityTypes"/>).</param>
/// <param name="EntityId">Id de lo que cambió, como texto; nulo si no tiene.</param>
/// <param name="CompanyId">Empresa a la que pertenece lo que cambió; nula para lo que es de la plataforma.</param>
/// <param name="Changes">Campos que cambiaron con sus valores nuevos no sensibles; nulo si no hay nada que mostrar.</param>
public sealed record AuditEntry(string Action, string EntityType, string? EntityId, Guid? CompanyId, JsonObject? Changes = null)
{
    /// <summary>
    /// Quién hizo la acción, cuando el caso de uso lo sabe mejor que el contexto de la solicitud: por ejemplo, el usuario
    /// que acaba de iniciar sesión, que todavía llega sin credenciales. Nulo para tomarlo del contexto.
    /// </summary>
    public AuditActor? Actor { get; init; }
}

/// <summary>Quién hizo una acción auditada: su tipo y su id (usuario o API key), si lo tiene.</summary>
public sealed record AuditActor(ActorType Type, Guid? Id);
