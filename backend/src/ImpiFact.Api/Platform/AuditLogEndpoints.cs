using ImpiFact.Api.Endpoints;
using ImpiFact.Api.Http;
using ImpiFact.Api.OpenApi;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Features.Platform.AuditLogs;
using Microsoft.AspNetCore.Mvc;

namespace ImpiFact.Api.Platform;

/// <summary>
/// Visor de auditoría de la plataforma (<c>/plataforma/logs</c> del panel, fase 7b, T3). Cruza todas las empresas, así
/// que solo lo ve el administrador de la plataforma (<c>platform:*</c> sin empresa) y nunca muestra secretos: el caso de
/// uso enmascara al leer cualquier campo sensible de <c>changes</c>. Va en la sección de las empresas, junto a las otras
/// rutas de la plataforma.
/// </summary>
internal sealed class AuditLogEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/platform/audit-logs", List)
            .WithTags(ApiTags.Companies)
            .RequireAuthorization(ApiScopes.Platform)
            .Produces<PlatformAuditLogListResponse>()
            .WithOperationId("listPlatformAuditLogs")
            .WithSummary("Listar los registros de auditoría de la plataforma")
            .WithDescription(
                "Devuelve en `items` los registros de auditoría de todas las empresas, del más reciente al más antiguo: `id`, " +
                "`created_at`, la empresa (`company_id`, `company_name`, `company_nit` y `company_dv`, nulos si el registro no " +
                "es de una empresa), quién hizo el cambio (`actor_type`: `anonymous`, `user`, `api_key`, `platform` o `system`; " +
                "`actor_id`), `action`, `entity_type`, `entity_id`, `correlation_id`, `ip`, `user_agent` y `changes`. En " +
                "`changes` el valor de todo campo sensible (PIN, contraseñas, certificados, llaves, tokens, cifrados y hashes) " +
                "llega como `***`. Filtros opcionales: `company_nit` (NIT sin dígito de verificación, solo dígitos), `action` y " +
                "`entity_type` (exactos, sin distinguir mayúsculas, hasta 100 caracteres), `actor_type` (uno de los cinco " +
                "nombres) y el rango `from`/`to` (`yyyy-MM-dd`, días del calendario de Colombia, ambos incluidos). Pagina por " +
                "cursor: `limit` (20 por defecto, máximo 100) y `cursor` con el `next_cursor` de la página anterior (nulo en la " +
                "última). Un filtro inválido, `from` posterior a `to` o un cursor ajeno responden 422. Pide `platform:*` sin " +
                "empresa; otra credencial: 403.");
    }

    private static async Task<IResult> List(
        [FromQuery(Name = "company_nit")] string? companyNit,
        [FromQuery(Name = "action")] string? action,
        [FromQuery(Name = "entity_type")] string? entityType,
        [FromQuery(Name = "actor_type")] string? actorType,
        [FromQuery(Name = "from")] string? from,
        [FromQuery(Name = "to")] string? to,
        [FromQuery(Name = "cursor")] string? cursor,
        [FromQuery(Name = "limit")] int? limit,
        IHandler<ListPlatformAuditLogsQuery, PlatformAuditLogListResponse> handler,
        CancellationToken ct) =>
        (await handler.HandleAsync(
            new ListPlatformAuditLogsQuery
            {
                CompanyNit = companyNit, Action = action, EntityType = entityType, ActorType = actorType, From = from, To = to,
                Cursor = cursor, Limit = limit,
            },
            ct)).ToHttpResult();
}
