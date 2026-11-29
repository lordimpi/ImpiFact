using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Platform;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Application.Features.Platform.Monitoring;
using ImpiFact.Application.Tests.Features.Companies;

namespace ImpiFact.Application.Tests.Features.Platform;

/// <summary>
/// Monitoring of the platform screen (phase 7b, T2, S3.2): the DIAN status rule over the last hour of saved calls, the
/// queue block, the merge of the two error sources (newest first, at most 20) and the platform-only guard. The SQL of
/// each number is covered by the integration tests on the three engines.
/// </summary>
public sealed class PlatformMonitoringTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 10, 0, 0, TimeSpan.Zero);

    private FakeMonitoringReads _reads = null!;

    [SetUp]
    public void SetUp() => _reads = new FakeMonitoringReads();

    [TestCase(0, 0, "unknown")]
    [TestCase(1, 0, "ok")]
    [TestCase(1, 1, "degraded")]
    [TestCase(2, 1, "ok")]
    [TestCase(3, 1, "ok")]
    [TestCase(3, 2, "degraded")]
    [TestCase(4, 2, "ok")]
    [TestCase(10, 6, "degraded")]
    public void The_dian_status_is_unknown_without_calls_and_degraded_when_most_failed(int calls, int failures, string status) =>
        Assert.That(DianPlatformStatus.From(calls, failures), Is.EqualTo(status));

    [Test]
    public async Task The_dian_block_reads_the_last_hour_of_calls()
    {
        var lastAnswer = Now.AddMinutes(-3);
        var lastFailure = Now.AddMinutes(-7);
        _reads.Dian = new DianCallSummary(5, 3, lastAnswer, lastFailure);

        var result = await Get(Platform());

        var dian = result.Value.Dian;
        Assert.Multiple(() =>
        {
            Assert.That(_reads.DianSince, Is.EqualTo(Now.AddHours(-1)));
            Assert.That(dian.Status, Is.EqualTo("degraded"));
            Assert.That(dian.WindowMinutes, Is.EqualTo(60));
            Assert.That(dian.Calls, Is.EqualTo(5));
            Assert.That(dian.CommunicationFailures, Is.EqualTo(3));
            Assert.That(dian.LastAnswerAt, Is.EqualTo(lastAnswer));
            Assert.That(dian.LastFailureAt, Is.EqualTo(lastFailure));
            Assert.That(result.Value.GeneratedAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task The_queue_block_counts_each_state_and_the_age_of_the_oldest_pending_message()
    {
        _reads.Queue = new PlatformQueueSnapshot(4, 1, 9, 2, Now.AddMinutes(-90).AddSeconds(-30), 3, 5, 1, 2);

        var queue = (await Get(Platform())).Value.Queue;

        Assert.Multiple(() =>
        {
            Assert.That(queue.Outbox.Pending, Is.EqualTo(4));
            Assert.That(queue.Outbox.Processing, Is.EqualTo(1));
            Assert.That(queue.Outbox.Done, Is.EqualTo(9));
            Assert.That(queue.Outbox.Failed, Is.EqualTo(2));
            Assert.That(queue.Outbox.OldestPendingAt, Is.EqualTo(Now.AddMinutes(-90).AddSeconds(-30)));
            Assert.That(queue.Outbox.OldestPendingAgeSeconds, Is.EqualTo(5430));
            Assert.That(queue.Documents.Sent, Is.EqualTo(3));
            Assert.That(queue.Documents.Unconfirmed, Is.EqualTo(5));
            Assert.That(queue.Batches.Queued, Is.EqualTo(1));
            Assert.That(queue.Batches.Sent, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Without_pending_messages_the_oldest_pending_is_null()
    {
        _reads.Queue = new PlatformQueueSnapshot(0, 0, 0, 0, null, 0, 0, 0, 0);

        var outbox = (await Get(Platform())).Value.Queue.Outbox;

        Assert.Multiple(() =>
        {
            Assert.That(outbox.OldestPendingAt, Is.Null);
            Assert.That(outbox.OldestPendingAgeSeconds, Is.Null);
        });
    }

    [Test]
    public async Task A_pending_message_created_after_now_has_age_zero()
    {
        _reads.Queue = new PlatformQueueSnapshot(1, 0, 0, 0, Now.AddSeconds(5), 0, 0, 0, 0);

        var outbox = (await Get(Platform())).Value.Queue.Outbox;

        Assert.That(outbox.OldestPendingAgeSeconds, Is.EqualTo(0), "A clock skew between the Worker and the API never shows a negative age.");
    }

    [Test]
    public async Task The_recent_errors_merge_both_sources_newest_first_with_at_most_twenty()
    {
        for (var minute = 0; minute < 15; minute++)
        {
            _reads.OutboxErrors.Add(Error(PlatformErrorSource.Outbox, Now.AddMinutes(-2 * minute)));
            _reads.DocumentErrors.Add(Error(PlatformErrorSource.Document, Now.AddMinutes(-2 * minute - 1)));
        }

        var errors = (await Get(Platform())).Value.RecentErrors;

        Assert.Multiple(() =>
        {
            Assert.That(_reads.OutboxTake, Is.EqualTo(20), "Each source brings at most the cap, so the merge never misses one.");
            Assert.That(_reads.DocumentTake, Is.EqualTo(20));
            Assert.That(errors, Has.Count.EqualTo(20));
            Assert.That(errors.Select(error => error.OccurredAt), Is.Ordered.Descending);
            Assert.That(errors[0].Source, Is.EqualTo("outbox"));
            Assert.That(errors[1].Source, Is.EqualTo("document"));
            Assert.That(errors[^1].OccurredAt, Is.EqualTo(Now.AddMinutes(-19)));
        });
    }

    [Test]
    public async Task A_recent_error_names_its_company_type_message_and_document()
    {
        var companyId = Guid.NewGuid();
        var documentId = Guid.NewGuid();
        _reads.DocumentErrors.Add(new PlatformErrorRow(
            PlatformErrorSource.Document, documentId, Now.AddMinutes(-1), companyId, "Empresa Uno S.A.S.", "900123456", "rejected",
            "Regla: FAU14, Rechazo: el valor a pagar no coincide.", "SETP990001008"));
        _reads.OutboxErrors.Add(new PlatformErrorRow(
            PlatformErrorSource.Outbox, Guid.NewGuid(), Now.AddMinutes(-2), null, null, null, "SendEmail", "SmtpException: timeout", null));

        var errors = (await Get(Platform())).Value.RecentErrors;

        Assert.Multiple(() =>
        {
            Assert.That(errors[0].Source, Is.EqualTo("document"));
            Assert.That(errors[0].Id, Is.EqualTo(documentId));
            Assert.That(errors[0].CompanyId, Is.EqualTo(companyId));
            Assert.That(errors[0].CompanyName, Is.EqualTo("Empresa Uno S.A.S."));
            Assert.That(errors[0].CompanyNit, Is.EqualTo("900123456"));
            Assert.That(errors[0].Type, Is.EqualTo("rejected"));
            Assert.That(errors[0].Message, Is.EqualTo("Regla: FAU14, Rechazo: el valor a pagar no coincide."));
            Assert.That(errors[0].DocumentNumber, Is.EqualTo("SETP990001008"));
            Assert.That(errors[1].Source, Is.EqualTo("outbox"));
            Assert.That(errors[1].CompanyId, Is.Null, "A system message has no company.");
            Assert.That(errors[1].DocumentNumber, Is.Null);
        });
    }

    [Test]
    public async Task Two_errors_at_the_same_time_keep_a_stable_order()
    {
        var first = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000001");
        _reads.OutboxErrors.Add(Error(PlatformErrorSource.Outbox, Now) with { Id = second });
        _reads.DocumentErrors.Add(Error(PlatformErrorSource.Document, Now) with { Id = first });

        var errors = (await Get(Platform())).Value.RecentErrors;

        Assert.That(errors.Select(error => error.Id), Is.EqualTo(new[] { first, second }));
    }

    [Test]
    public async Task A_company_credential_gets_403_and_reads_nothing()
    {
        var tenant = new FakeTenant { CompanyId = Guid.NewGuid(), Actor = ActorType.ApiKey, Scopes = new HashSet<string> { ApiScopes.Platform } };

        var result = await Get(tenant);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Type, Is.EqualTo(ErrorType.Forbidden));
            Assert.That(result.Error.Code, Is.EqualTo("platform.platform_only"));
            Assert.That(_reads.Reads, Is.Zero);
        });
    }

    [Test]
    public async Task A_user_without_the_platform_scope_gets_403()
    {
        var tenant = new FakeTenant { Actor = ActorType.User, Scopes = new HashSet<string> { ApiScopes.DocumentsRead } };

        var result = await Get(tenant);

        Assert.That(result.Error.Type, Is.EqualTo(ErrorType.Forbidden));
    }

    [Test]
    public async Task A_platform_user_without_a_company_reads_the_monitoring()
    {
        var tenant = new FakeTenant { Actor = ActorType.User, Scopes = new HashSet<string> { ApiScopes.Platform } };

        var result = await Get(tenant);

        Assert.That(result.IsSuccess, Is.True);
    }

    private static FakeTenant Platform() => new() { Actor = ActorType.Platform };

    private static PlatformErrorRow Error(PlatformErrorSource source, DateTimeOffset at) =>
        new(source, Guid.NewGuid(), at, Guid.NewGuid(), "Empresa", "900000001", "failed", "error", null);

    private Task<Result<PlatformMonitoringResponse>> Get(FakeTenant tenant) =>
        new GetPlatformMonitoringHandler(_reads, tenant, new FakeClock(Now)).HandleAsync(new GetPlatformMonitoringQuery(), CancellationToken.None);

    private sealed class FakeMonitoringReads : IPlatformMonitoringReads
    {
        public DianCallSummary Dian { get; set; } = new(0, 0, null, null);

        public PlatformQueueSnapshot Queue { get; set; } = new(0, 0, 0, 0, null, 0, 0, 0, 0);

        public List<PlatformErrorRow> OutboxErrors { get; } = [];

        public List<PlatformErrorRow> DocumentErrors { get; } = [];

        public DateTimeOffset? DianSince { get; private set; }

        public int OutboxTake { get; private set; }

        public int DocumentTake { get; private set; }

        public int Reads { get; private set; }

        public Task<DianCallSummary> DianCallsAsync(DateTimeOffset since, CancellationToken ct)
        {
            Reads++;
            DianSince = since;
            return Task.FromResult(Dian);
        }

        public Task<PlatformQueueSnapshot> QueueAsync(CancellationToken ct)
        {
            Reads++;
            return Task.FromResult(Queue);
        }

        public Task<IReadOnlyList<PlatformErrorRow>> OutboxErrorsAsync(int take, CancellationToken ct)
        {
            Reads++;
            OutboxTake = take;
            return Task.FromResult<IReadOnlyList<PlatformErrorRow>>(OutboxErrors.OrderByDescending(row => row.OccurredAt).Take(take).ToList());
        }

        public Task<IReadOnlyList<PlatformErrorRow>> DocumentErrorsAsync(int take, CancellationToken ct)
        {
            Reads++;
            DocumentTake = take;
            return Task.FromResult<IReadOnlyList<PlatformErrorRow>>(DocumentErrors.OrderByDescending(row => row.OccurredAt).Take(take).ToList());
        }
    }
}
