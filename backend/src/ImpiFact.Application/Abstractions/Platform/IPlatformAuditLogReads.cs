using ImpiFact.Domain.Common;

namespace ImpiFact.Application.Abstractions.Platform;

/// <summary>
/// Visor de auditoría de la plataforma (<c>/plataforma/logs</c>, fase 7b, T3) sobre <c>audit_logs</c>, con el nombre y
/// el NIT de la empresa de cada registro (tabla <c>companies</c> del módulo Company). Cruza todas las empresas: solo lo
/// usa la plataforma.
/// </summary>
public interface IPlatformAuditLogReads
{
    /// <summary>Registros del más reciente al más viejo (por <c>id</c> descendente), antes de <see cref="PlatformAuditLogFilter.BeforeId"/>.</summary>
    Task<IReadOnlyList<PlatformAuditLogRow>> ListAsync(PlatformAuditLogFilter filter, CancellationToken ct);
}

/// <summary>Una página pedida al visor de auditoría. Los textos llegan ya validados y sin espacios alrededor.</summary>
/// <param name="CompanyNit">NIT de la empresa (sin dígito de verificación); nulo para todas.</param>
/// <param name="Action">Acción exacta, sin distinguir mayúsculas; nula para todas.</param>
/// <param name="EntityType">Tipo de entidad exacto, sin distinguir mayúsculas; nulo para todos.</param>
/// <param name="ActorType">Tipo de actor; nulo para todos.</param>
/// <param name="CreatedFrom">Primer instante incluido (inicio del día en Colombia, en UTC); nulo sin límite.</param>
/// <param name="CreatedUntil">Primer instante excluido (inicio del día siguiente en Colombia, en UTC); nulo sin límite.</param>
/// <param name="BeforeId">Id del último registro de la página anterior; nulo para la primera página.</param>
/// <param name="Take">Máximo de filas que devuelve la consulta.</param>
public sealed record PlatformAuditLogFilter(
    string? CompanyNit,
    string? Action,
    string? EntityType,
    ActorKind? ActorType,
    DateTimeOffset? CreatedFrom,
    DateTimeOffset? CreatedUntil,
    long? BeforeId,
    int Take);

/// <summary>Un registro de auditoría tal como está guardado, con los datos de su empresa si la tiene.</summary>
/// <param name="CompanyName">Razón social; nula si el registro no es de una empresa o la empresa ya no existe.</param>
/// <param name="CompanyNit">NIT sin dígito de verificación; nulo como <paramref name="CompanyName"/>.</param>
/// <param name="Changes">Texto JSON de <c>changes</c> sin tocar; quien lo muestra enmascara lo sensible.</param>
public sealed record PlatformAuditLogRow(
    long Id,
    DateTimeOffset CreatedAt,
    Guid? CompanyId,
    string? CompanyName,
    string? CompanyNit,
    string? CompanyDv,
    ActorKind ActorType,
    Guid? ActorId,
    string Action,
    string EntityType,
    string? EntityId,
    string? CorrelationId,
    string? Ip,
    string? UserAgent,
    string? Changes);
