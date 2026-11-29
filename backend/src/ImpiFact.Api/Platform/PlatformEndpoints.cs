using ImpiFact.Api.Endpoints;
using ImpiFact.Api.Http;
using ImpiFact.Api.OpenApi;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Features.Platform.Monitoring;

namespace ImpiFact.Api.Platform;

/// <summary>
/// Endpoints del panel de la plataforma que no son de una empresa (fase 7b), bajo <c>/api/v1/platform/...</c>: por
/// ahora el monitoreo. Solo para el administrador de la plataforma (<c>platform:*</c> sin empresa). Cada endpoint solo
/// arma la solicitud, llama al caso de uso y traduce el resultado.
/// </summary>
internal sealed class PlatformEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/platform/monitoring", async (
                IHandler<GetPlatformMonitoringQuery, PlatformMonitoringResponse> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetPlatformMonitoringQuery(), ct)).ToHttpResult())
            // Misma sección del documento OpenAPI que el listado de empresas de la plataforma: cada sección necesita su
            // descripción en ApiTags.
            .WithTags(ApiTags.Companies)
            .RequireAuthorization(ApiScopes.Platform)
            .Produces<PlatformMonitoringResponse>()
            .WithOperationId("getPlatformMonitoring")
            .WithSummary("Ver el monitoreo de la plataforma")
            .WithDescription(
                "Responde en `generated_at` la hora de la consulta y tres bloques, con lo que está guardado en la base (los " +
                "envíos a la DIAN los hace el Worker). `dian`: las llamadas a la DIAN de todas las empresas terminadas en la " +
                "última hora (`window_minutes`: 60), envíos y consultas de estado: `calls`, `communication_failures` (sin " +
                "respuesta, o una respuesta 5xx sin respuesta legible de la DIAN; un rechazo o un SOAP Fault cuentan como " +
                "respuesta), `last_answer_at` y `last_failure_at` (nulos si no hubo), y `status`: `unknown` sin llamadas, " +
                "`degraded` si más de la mitad fueron fallas de comunicación y `ok` en otro caso. `queue`: los mensajes de la " +
                "bandeja de salida por estado (`outbox`: `pending`, `processing`, `done`, `failed` y, del pendiente más viejo, " +
                "`oldest_pending_at` y `oldest_pending_age_seconds`, nulos si no hay pendientes), los documentos que esperan " +
                "a la DIAN (`documents`: `sent`, enviados sin respuesta, y `unconfirmed`, sin confirmar) y los lotes " +
                "(`batches`: `queued`, esperando su envío, y `sent`, esperando los veredictos). `recent_errors`: los 20 " +
                "errores más recientes, del más reciente al más viejo, de dos fuentes (`source`): `outbox`, los mensajes " +
                "con error que no terminaron bien (pendientes de reintento, en proceso o fallidos; `type` es el tipo del " +
                "mensaje y `occurred_at` la hora en que quedó fallido o, si sigue reintentando, la de su creación), y " +
                "`document`, los documentos rechazados (`type`: `rejected`) o fallidos (`failed`), con `document_number` y " +
                "la hora de su último cambio. Cada error trae `id`, la empresa (`company_id`, `company_name` y `company_nit`, " +
                "nulos en un mensaje del sistema) y `message`. Pide `platform:*` sin empresa; otra credencial: 403.");
    }
}
