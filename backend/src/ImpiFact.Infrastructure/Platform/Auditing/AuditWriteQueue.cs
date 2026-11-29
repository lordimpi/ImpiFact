using System.Threading.Channels;
using ImpiFact.Domain.Platform;
using ImpiFact.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ImpiFact.Infrastructure.Platform.Auditing;

/// <summary>
/// Cola en memoria de los registros de auditoría que se guardan aparte (<c>IAuditTrail.RecordDetached</c>), como el
/// inicio de sesión fallido: deben quedar aunque la transacción del comando se revierta, y la solicitud no espera la
/// escritura, para que la respuesta tarde lo mismo exista o no el correo. No se lanza una tarea suelta: usaría el
/// contexto de la solicitud, que se libera al responder. <see cref="AuditWriter"/> los guarda con su propio ámbito.
/// </summary>
/// <remarks>Si la cola se llena (un ataque de fuerza bruta muy grande) los registros nuevos se descartan con un aviso.</remarks>
internal sealed class AuditWriteQueue(ILogger<AuditWriteQueue> logger)
{
    private const int Capacity = 10_000;

    private readonly Channel<AuditLog> _queue = Channel.CreateBounded<AuditLog>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
    });

    public ChannelReader<AuditLog> Reader => _queue.Reader;

    /// <summary>Encola el registro. Nunca espera.</summary>
    public void Enqueue(AuditLog log)
    {
        if (!_queue.Writer.TryWrite(log))
        {
            logger.LogWarning("The audit queue is full; the {AuditAction} log was dropped.", log.Action);
        }
    }
}

/// <summary>Servicio en segundo plano que guarda en <c>audit_logs</c> los registros de <see cref="AuditWriteQueue"/>.</summary>
internal sealed class AuditWriter(AuditWriteQueue queue, IServiceScopeFactory scopes, ILogger<AuditWriter> logger) : BackgroundService
{
    /// <summary>Plazo para guardar lo que quedó en la cola cuando el proceso se apaga.</summary>
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var log in queue.Reader.ReadAllAsync(stoppingToken))
            {
                await WriteAsync(log, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // El proceso se apaga: se guarda lo que quedó, con un plazo corto.
            using var drain = new CancellationTokenSource(DrainTimeout);
            while (!drain.IsCancellationRequested && queue.Reader.TryRead(out var pending))
            {
                await WriteAsync(pending, drain.Token);
            }
        }
    }

    private async Task WriteAsync(AuditLog log, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ImpiFactDbContext>();
            db.Set<AuditLog>().Add(log);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Un fallo aquí no detiene la cola: el siguiente registro se intenta igual.
            logger.LogError(exception, "Could not store the {AuditAction} audit log.", log.Action);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("The {AuditAction} audit log was not stored: the process is shutting down.", log.Action);
        }
    }
}
