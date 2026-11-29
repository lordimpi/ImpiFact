using ImpiFact.Api.Endpoints;
using ImpiFact.Api.Http;
using ImpiFact.Api.OpenApi;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Features.Companies.Backups;

namespace ImpiFact.Api.Companies;

/// <summary>
/// Respaldos por empresa (fase 7b, T7, S6.1): la empresa pide, lista y descarga los suyos y los programa en
/// <c>/api/v1/backups</c> con <c>config:write</c>; la plataforma, para cualquier empresa, en
/// <c>/api/v1/platform/companies/{nit}/backups</c> con <c>platform:*</c>. El ZIP lo arma el Worker en segundo plano.
/// </summary>
internal sealed class BackupEndpoints : IEndpointModule
{
    private const string ZipContentType = "application/zip";

    private const string Contents =
        " El ZIP trae los archivos de cada documento emitido (XML firmado, AttachedDocument, PDF, respuesta de la DIAN y JSON " +
        "de la solicitud, en `documents/{número}_{id}/`), los datos en JSON (`data/`: empresa, clientes, productos, " +
        "resoluciones, documentos, documentos recibidos y eventos RADIAN) y `manifest.json` con la fecha y los conteos. " +
        "Nunca trae secretos: ni el PIN, ni el id del software o del set de pruebas, ni el certificado o su contraseña, ni la " +
        "llave técnica, ni el usuario o la contraseña del correo, ni llaves de API, hashes o tokens.";

    private const string Statuses =
        " Cada respaldo trae `id`, `status` (`pending`, `processing`, `ready`, `failed` o `expired`), `kind` (`manual` o " +
        "`scheduled`), `requested_by` (`user`, `api_key`, `platform` o `system`), `created_at`, `started_at`, " +
        "`completed_at`, `expires_at` (uno manual vence a los 7 días de quedar listo; uno programado no tiene fecha y se " +
        "conservan los últimos 4), `size_bytes` y `error`.";

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var company = endpoints.MapGroup("/api/v1/backups").WithTags(ApiTags.Companies).RequireAuthorization(ApiScopes.ConfigWrite);
        company.MapPost("/", async (IHandler<RequestCompanyBackupCommand, BackupResponse> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new RequestCompanyBackupCommand(), ct)).ToHttpResult(Accepted))
            .Produces<BackupResponse>(StatusCodes.Status202Accepted)
            .WithOperationId("requestCompanyBackup")
            .WithSummary("Pedir un respaldo de la empresa")
            .WithDescription(
                "Pide un respaldo de la empresa de la credencial y responde 202 con el respaldo pendiente: el Worker arma el ZIP " +
                "en segundo plano y, al terminar, deja un aviso en la campana. Solo uno pendiente o en proceso a la vez: otro " +
                "responde 409 (`backup.already_pending`). Queda en la auditoría (`company.backup_requested`)." + Contents);
        company.MapGet("/", async (IHandler<ListCompanyBackupsQuery, BackupListResponse> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new ListCompanyBackupsQuery(), ct)).ToHttpResult())
            .Produces<BackupListResponse>()
            .WithOperationId("listCompanyBackups")
            .WithSummary("Listar los respaldos de la empresa")
            .WithDescription(
                "Los 20 respaldos más recientes de la empresa de la credencial, del más nuevo al más viejo, en `items`, y en " +
                "`has_active` si hay uno pendiente o en proceso." + Statuses);
        company.MapGet("/{id:guid}/download", async (
                Guid id, IHandler<DownloadCompanyBackupCommand, BackupDownload> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new DownloadCompanyBackupCommand(id), ct)).ToHttpResult(Zip))
            .Produces(StatusCodes.Status200OK, contentType: ZipContentType)
            .WithOperationId("downloadCompanyBackup")
            .WithSummary("Descargar un respaldo de la empresa")
            .WithDescription(
                "Descarga el ZIP del respaldo `{id}` (`respaldo-{nit}-{aaaammdd}.zip`) y deja la descarga en la auditoría " +
                "(`company.backup_downloaded`). Uno de otra empresa responde 404 (`backup.not_found`), igual que uno que no " +
                "existe; uno vencido, 404 (`backup.expired`); uno pendiente o en proceso, 409 (`backup.not_ready`); uno " +
                "fallido, 409 (`backup.failed`)." + Contents);
        company.MapGet("/schedule", async (IHandler<GetBackupScheduleQuery, BackupScheduleResponse> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetBackupScheduleQuery(), ct)).ToHttpResult())
            .Produces<BackupScheduleResponse>()
            .WithOperationId("getBackupSchedule")
            .WithSummary("Ver la programación de los respaldos")
            .WithDescription(
                "La programación de la empresa de la credencial: `frequency` (`off`, `weekly` o `monthly`), `next_run_at` " +
                "(desde cuándo toca el próximo respaldo programado; nulo si está apagada), `scheduled_to_keep` (respaldos " +
                "programados que se conservan: 4) y `manual_retention_days` (días que dura uno manual: 7).");
        company.MapPut("/schedule", async (
                SetBackupScheduleCommand body, IHandler<SetBackupScheduleCommand, BackupScheduleResponse> handler, CancellationToken ct) =>
                (await handler.HandleAsync(body, ct)).ToHttpResult())
            .Produces<BackupScheduleResponse>()
            .WithRequestExamples(ExampleBodies.BackupSchedule)
            .WithOperationId("setBackupSchedule")
            .WithSummary("Programar los respaldos")
            .WithDescription(
                "Cambia la frecuencia de los respaldos programados: `off`, `weekly` (semanal) o `monthly` (mensual); otro valor " +
                "responde 422. Al encenderla o cambiar la frecuencia, el primer respaldo programado se genera en la madrugada " +
                "del día siguiente (hora de Colombia) y después cada semana o cada mes. Repetir la misma frecuencia no cambia " +
                "la fecha. Se conservan los últimos 4 respaldos programados; los más viejos se borran.");

        var platform = endpoints.MapGroup("/api/v1/platform/companies/{nit}/backups").WithTags(ApiTags.Companies)
            .RequireAuthorization(ApiScopes.Platform);
        platform.MapPost("/", async (
                string nit, IHandler<RequestPlatformCompanyBackupCommand, BackupResponse> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new RequestPlatformCompanyBackupCommand(nit), ct)).ToHttpResult(Accepted))
            .Produces<BackupResponse>(StatusCodes.Status202Accepted)
            .WithOperationId("requestPlatformCompanyBackup")
            .WithSummary("Pedir un respaldo de una empresa")
            .WithDescription(
                "La plataforma pide un respaldo de la empresa del NIT, con las mismas reglas de `POST /api/v1/backups`: 202 con " +
                "el respaldo pendiente y 409 (`backup.already_pending`) si ya hay uno en proceso. NIT inexistente: 404 " +
                "(`company.not_found`). Pide `platform:*` sin empresa; otra credencial: 403.");
        platform.MapGet("/", async (
                string nit, IHandler<ListPlatformCompanyBackupsQuery, BackupListResponse> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new ListPlatformCompanyBackupsQuery(nit), ct)).ToHttpResult())
            .Produces<BackupListResponse>()
            .WithOperationId("listPlatformCompanyBackups")
            .WithSummary("Listar los respaldos de una empresa")
            .WithDescription(
                "Los 20 respaldos más recientes de la empresa del NIT, como `GET /api/v1/backups`." + Statuses +
                " NIT inexistente: 404 (`company.not_found`). Pide `platform:*` sin empresa; otra credencial: 403.");
        platform.MapGet("/{id:guid}/download", async (
                string nit, Guid id, IHandler<DownloadPlatformCompanyBackupCommand, BackupDownload> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new DownloadPlatformCompanyBackupCommand(nit, id), ct)).ToHttpResult(Zip))
            .Produces(StatusCodes.Status200OK, contentType: ZipContentType)
            .WithOperationId("downloadPlatformCompanyBackup")
            .WithSummary("Descargar un respaldo de una empresa")
            .WithDescription(
                "Descarga el ZIP del respaldo `{id}` de la empresa del NIT, con las mismas respuestas de " +
                "`GET /api/v1/backups/{id}/download`, y deja la descarga en la auditoría. Un respaldo de otra empresa responde " +
                "404 (`backup.not_found`). Pide `platform:*` sin empresa; otra credencial: 403.");
    }

    private static IResult Accepted(BackupResponse backup) => TypedResults.Accepted((string?)null, backup);

    private static IResult Zip(BackupDownload download) => TypedResults.Stream(download.Content, ZipContentType, download.FileName);
}
