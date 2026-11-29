using System.Collections.Concurrent;
using System.Diagnostics;
using ImpiFact.Domain.Platform;
using ImpiFact.Infrastructure.Platform.Auditing;
using ImpiFact.Integration.Tests.Identity;
using Microsoft.Extensions.Logging;

namespace ImpiFact.Integration.Tests.Platform.AuditQueue;

/// <summary>
/// The in-memory queue of the detached audit logs, such as a failed login (phase 7b, T3c, S3.4): a write in progress when
/// the process stops joins the bounded drain instead of being dropped, the drain never outlives its timeout, and a full
/// queue drops new logs without blocking and warns once per burst instead of once per dropped log. No database: the store
/// is a fake.
/// </summary>
public sealed class AuditWriteQueueTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Test]
    public async Task A_write_in_progress_at_shutdown_is_stored_by_the_drain_with_the_rest_of_the_queue()
    {
        using var logging = Logging(out var entries);
        var queue = new AuditWriteQueue(logging.CreateLogger<AuditWriteQueue>());
        var stored = new ConcurrentQueue<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var interrupted = 0;
        async Task Store(AuditLog log, CancellationToken ct)
        {
            if (log.Action == "first" && Interlocked.Exchange(ref interrupted, 1) == 0)
            {
                // La primera escritura queda en curso hasta que el proceso se apaga.
                started.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }

            stored.Enqueue(log.Action);
        }

        queue.Enqueue(Log("first"));
        queue.Enqueue(Log("second"));
        using var stopping = new CancellationTokenSource();
        var run = AuditWriter.RunAsync(queue.Reader, Store, logging.CreateLogger("AuditWriter"), TimeSpan.FromSeconds(5), stopping.Token);
        await started.Task.WaitAsync(Wait);
        await stopping.CancelAsync();
        await run.WaitAsync(Wait);

        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.EqualTo(new[] { "first", "second" }));
            Assert.That(entries.Where(entry => entry.StartsWith("Warning", StringComparison.Ordinal)), Is.Empty, string.Join("\n", entries));
        });
    }

    [Test]
    public async Task The_drain_stops_at_its_timeout_with_one_warning_when_the_store_does_not_answer()
    {
        using var logging = Logging(out var entries);
        var queue = new AuditWriteQueue(logging.CreateLogger<AuditWriteQueue>());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Store(AuditLog log, CancellationToken ct)
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }

        for (var i = 0; i < 5; i++)
        {
            queue.Enqueue(Log($"log-{i}"));
        }

        using var stopping = new CancellationTokenSource();
        var run = AuditWriter.RunAsync(queue.Reader, Store, logging.CreateLogger("AuditWriter"), TimeSpan.FromMilliseconds(200), stopping.Token);
        await started.Task.WaitAsync(Wait);
        var clock = Stopwatch.StartNew();
        await stopping.CancelAsync();
        await run.WaitAsync(Wait);

        var warnings = entries.Where(entry => entry.StartsWith("Warning", StringComparison.Ordinal)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
            Assert.That(warnings, Has.Count.EqualTo(1), string.Join("\n", entries));
            Assert.That(warnings.Single(), Does.Contain("5"), "The warning counts the logs that were not stored.");
        });
    }

    [Test]
    public void A_full_queue_drops_new_logs_without_blocking_and_warns_once_per_burst_with_the_count()
    {
        using var logging = Logging(out var entries);
        var queue = new AuditWriteQueue(logging.CreateLogger<AuditWriteQueue>(), capacity: 2);

        for (var i = 0; i < 50; i++)
        {
            queue.Enqueue(Log($"log-{i}"));
        }

        var duringBurst = entries.Count(entry => entry.StartsWith("Warning", StringComparison.Ordinal));
        Assert.That(queue.Reader.TryRead(out var oldest), Is.True);
        queue.Enqueue(Log("after-the-burst"));
        var afterBurst = entries.Where(entry => entry.StartsWith("Warning", StringComparison.Ordinal)).ToList();
        for (var i = 0; i < 3; i++)
        {
            queue.Enqueue(Log($"second-burst-{i}"));
        }

        var secondBurst = entries.Count(entry => entry.StartsWith("Warning", StringComparison.Ordinal)) - afterBurst.Count;
        Assert.Multiple(() =>
        {
            Assert.That(oldest!.Action, Is.EqualTo("log-0"));
            Assert.That(duringBurst, Is.EqualTo(1), string.Join("\n", entries));
            Assert.That(afterBurst, Has.Count.EqualTo(2), string.Join("\n", entries));
            Assert.That(afterBurst[1], Does.Contain("48"), "Once there is room again, one warning says how many were dropped.");
            Assert.That(secondBurst, Is.EqualTo(1), "A new burst warns again, once.");
        });
    }

    private static AuditLog Log(string action) =>
        new() { Action = action, EntityType = "prueba", CreatedAt = DateTimeOffset.UnixEpoch };

    private static ILoggerFactory Logging(out IReadOnlyCollection<string> entries)
    {
        var provider = new CapturingLoggerProvider();
        entries = provider.Entries;
        return LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(provider));
    }
}
