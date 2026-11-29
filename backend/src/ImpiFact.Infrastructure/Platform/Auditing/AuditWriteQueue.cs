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
/// <remarks>
/// Si la cola se llena (un ataque de fuerza bruta muy grande) los registros nuevos se descartan sin esperar. Para no llenar
/// los logs, se avisa una vez al empezar la racha de descartes y otra, con la cuenta, cuando vuelve a haber espacio.
/// </remarks>
internal sealed class AuditWriteQueue
{
    /// <summary>Registros que caben en la cola.</summary>
    internal const int DefaultCapacity = 10_000;

    private readonly ILogger<AuditWriteQueue> logger;

    private readonly Channel<AuditLog> _queue;

    public AuditWriteQueue(ILogger<AuditWriteQueue> logger)
        : this(logger, DefaultCapacity)
    {
    }

    /// <summary>Con otra capacidad, para las pruebas.</summary>
    internal AuditWriteQueue(ILogger<AuditWriteQueue> logger, int capacity)
    {
        this.logger = logger;
        _queue = Channel.CreateBounded<AuditLog>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
    }

    public ChannelReader<AuditLog> Reader => _queue.Reader;

    /// <summary>Registros descartados en la racha actual; cero mientras la cola tiene espacio.</summary>
    private long _dropped;

    /// <summary>Encola el registro. Nunca espera.</summary>
    public void Enqueue(AuditLog log)
    {
        if (!_queue.Writer.TryWrite(log))
        {
            // Solo el primer descarte de la racha avisa; los demás se cuentan.
            if (Interlocked.Increment(ref _dropped) == 1)
            {
                logger.LogWarning("The audit queue is full; new audit logs are dropped until it has room again (first: {AuditAction}).", log.Action);
            }

            return;
        }

        if (Interlocked.Read(ref _dropped) > 0 && Interlocked.Exchange(ref _dropped, 0) is var dropped and > 0)
        {
            logger.LogWarning("The audit queue has room again; {DroppedCount} audit logs were dropped while it was full.", dropped);
        }
    }
}

/// <summary>Servicio en segundo plano que guarda en <c>audit_logs</c> los registros de <see cref="AuditWriteQueue"/>.</summary>
internal sealed class AuditWriter(AuditWriteQueue queue, IServiceScopeFactory scopes, ILogger<AuditWriter> logger) : BackgroundService
{
    /// <summary>Plazo para guardar lo que quedó en la cola cuando el proceso se apaga.</summary>
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        RunAsync(queue.Reader, StoreAsync, logger, DrainTimeout, stoppingToken);

    /// <summary>El ciclo de la cola, aparte del guardado en la base para poder probarlo.</summary>
    internal static async Task RunAsync(
        ChannelReader<AuditLog> reader, Func<AuditLog, CancellationToken, Task> store, ILogger logger, TimeSpan drainTimeout,
        CancellationToken stoppingToken)
    {
        // El registro que se está escribiendo: si el apagado lo interrumpe, entra al vaciado con los que quedaron.
        AuditLog? inFlight = null;
        try
        {
            await foreach (var log in reader.ReadAllAsync(stoppingToken))
            {
                inFlight = log;
                await WriteAsync(log, store, logger, stoppingToken);
                inFlight = null;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            await DrainAsync(inFlight, reader, store, logger, drainTimeout);
        }
    }

    /// <summary>
    /// El proceso se apaga: guarda el registro interrumpido y lo que quedó en la cola, con un plazo corto. Si el plazo se
    /// cumple, se deja de escribir y un solo aviso dice cuántos registros no se guardaron.
    /// </summary>
    private static async Task DrainAsync(
        AuditLog? inFlight, ChannelReader<AuditLog> reader, Func<AuditLog, CancellationToken, Task> store, ILogger logger, TimeSpan drainTimeout)
    {
        using var drain = new CancellationTokenSource(drainTimeout);
        var pending = inFlight;
        try
        {
            // Con id, la escritura interrumpida alcanzó a guardarse: no se repite.
            if (pending is { Id: 0 })
            {
                await WriteAsync(pending, store, logger, drain.Token);
            }

            while (reader.TryRead(out pending))
            {
                await WriteAsync(pending, store, logger, drain.Token);
            }
        }
        catch (OperationCanceledException) when (drain.IsCancellationRequested)
        {
            var lost = 1 + (reader.CanCount ? reader.Count : 0);
            logger.LogWarning(
                "The audit queue drain timed out at shutdown; {LostCount} audit logs were not stored (first: {AuditAction}).",
                lost, pending?.Action);
        }
    }

    private async Task StoreAsync(AuditLog log, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ImpiFactDbContext>();
        db.Set<AuditLog>().Add(log);
        await db.SaveChangesAsync(ct);
    }

    private static async Task WriteAsync(AuditLog log, Func<AuditLog, CancellationToken, Task> store, ILogger logger, CancellationToken ct)
    {
        try
        {
            await store(log, ct);
        }
        catch (Exception exception) when (!(exception is OperationCanceledException && ct.IsCancellationRequested))
        {
            // Un fallo aquí no detiene la cola: el siguiente registro se intenta igual. La cancelación por el apagado
            // (o por el plazo del vaciado) sí sale, para que quien llama decida qué hacer con el registro.
            logger.LogError(exception, "Could not store the {AuditAction} audit log.", log.Action);
        }
    }
}
