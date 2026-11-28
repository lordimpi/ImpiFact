using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Features.Documents.Batches;
using ImpiFact.Domain.Documents;
using ImpiFact.Domain.Platform;
using ImpiFact.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImpiFact.Integration.Tests.DianSend;

/// <summary>
/// GetStatusZip of a sent batch when the DIAN answers about the whole ZIP and names no document (observed in habilitación:
/// one result without XmlDocumentKey nor XmlFileName). The answer is kept on the batch so it can be seen; no document gets a
/// verdict from it and the batch keeps being asked as before.
/// </summary>
[TestFixture]
[Category("Integration")]
public sealed class BatchPollTests
{
    [Test]
    public async Task An_answer_that_names_no_document_is_kept_on_the_batch_and_the_documents_keep_waiting()
    {
        await using var host = await DianSendHost.StartAsync();
        var issuer = await host.CreateIssuerAsync();
        var (batch, documents) = await SentBatchAsync(host, issuer);
        host.Dian.Reply(BatchReplies.GetStatusZip(new BatchVerdict(null, null, false, "2") { Description = BatchReplies.InProcessDescription }));

        await host.RunOutboxAsync();

        var stored = await BatchAsync(host, batch.Id);
        var polls = await host.MessagesAsync(issuer.CompanyId, OutboxMessageTypes.PollDocumentBatchStatus);
        Assert.Multiple(async () =>
        {
            Assert.That((stored.Status, stored.DianStatusCode, stored.DianStatusDescription),
                Is.EqualTo((DocumentBatchStatus.Sent, (string?)"2", (string?)BatchReplies.InProcessDescription)));
            Assert.That(stored.ErrorMessages, Is.EqualTo(new[] { "Mensaje inicial del lote." }), "An answer without messages keeps the earlier ones.");
            Assert.That(stored.ResponseFileKey, Is.Not.Null.And.Not.EqualTo("send-bill-async.xml"), "The GetStatusZip body is kept.");
            foreach (var document in documents)
            {
                Assert.That((await host.DocumentAsync(document.Id)).Status, Is.EqualTo(DocumentStatus.Sent));
            }

            Assert.That(polls.Select(poll => poll.Status), Is.EqualTo(new[] { OutboxStatus.Done, OutboxStatus.Pending }));
            Assert.That(polls[1].NextAttemptAt, Is.EqualTo(host.Clock.UtcNow.AddMinutes(1)));
            Assert.That(host.Logs.Entries, Has.Some.Contains($"GetStatusZip for batch {batch.Id} answered without naming a document: status 2, {BatchReplies.InProcessDescription}"));
        });
    }

    [Test]
    public async Task A_rejection_that_names_no_document_is_kept_on_the_batch_without_rejecting_its_documents()
    {
        await using var host = await DianSendHost.StartAsync();
        var issuer = await host.CreateIssuerAsync();
        var (batch, documents) = await SentBatchAsync(host, issuer);
        host.Dian.Reply(BatchReplies.GetStatusZip(new BatchVerdict(null, null, false, "99", "Archivo ZIP corrupto.")));

        await host.RunOutboxAsync();

        var stored = await BatchAsync(host, batch.Id);
        Assert.Multiple(async () =>
        {
            Assert.That((stored.Status, stored.DianStatusCode, stored.DianStatusDescription),
                Is.EqualTo((DocumentBatchStatus.Sent, (string?)"99", (string?)"Validación contiene errores en campos mandatorios.")));
            Assert.That(stored.ErrorMessages, Is.EqualTo(new[] { "Archivo ZIP corrupto." }));
            foreach (var document in documents)
            {
                Assert.That((await host.DocumentAsync(document.Id)).Status, Is.EqualTo(DocumentStatus.Sent), "No verdict is invented for a document.");
                Assert.That(await host.SubmissionsAsync(document.Id), Is.Empty);
            }

            Assert.That((await host.MessagesAsync(issuer.CompanyId, OutboxMessageTypes.PollDocumentBatchStatus)).Select(poll => poll.Status),
                Is.EqualTo(new[] { OutboxStatus.Done, OutboxStatus.Pending }));
        });
    }

    [Test]
    public async Task An_answer_that_names_a_document_still_gives_it_its_verdict_and_leaves_the_batch_answer_alone()
    {
        await using var host = await DianSendHost.StartAsync();
        var issuer = await host.CreateIssuerAsync();
        var (batch, documents) = await SentBatchAsync(host, issuer);
        host.Dian.Reply(BatchReplies.GetStatusZip(new BatchVerdict(documents[0].Cufe, null, false, "99", DianReplies.Rejection)));

        await host.RunOutboxAsync();

        var stored = await BatchAsync(host, batch.Id);
        Assert.Multiple(async () =>
        {
            Assert.That((await host.DocumentAsync(documents[0].Id)).Status, Is.EqualTo(DocumentStatus.Rejected));
            Assert.That((await host.DocumentAsync(documents[1].Id)).Status, Is.EqualTo(DocumentStatus.Sent));
            Assert.That((stored.DianStatusCode, stored.DianStatusDescription, stored.ResponseFileKey),
                Is.EqualTo(((string?)null, (string?)null, (string?)"send-bill-async.xml")));
        });
    }

    [Test]
    public async Task An_answer_that_the_company_may_not_send_batches_fails_the_documents_and_stops_asking()
    {
        await using var host = await DianSendHost.StartAsync();
        var issuer = await host.CreateIssuerAsync();
        var (batch, documents) = await SentBatchAsync(host, issuer);
        host.Dian.Reply(BatchReplies.GetStatusZip(new BatchVerdict(null, null, false, "2") { Description = BatchReplies.NotAuthorizedDescription }));

        await host.RunOutboxAsync();

        var stored = await BatchAsync(host, batch.Id);
        var notice = (await host.NotificationsAsync(issuer.CompanyId)).Single();
        Assert.Multiple(async () =>
        {
            Assert.That((stored.Status, stored.DianStatusCode, stored.DianStatusDescription),
                Is.EqualTo((DocumentBatchStatus.Completed, (string?)"2", (string?)BatchReplies.NotAuthorizedDescription)));
            Assert.That(stored.CompletedAt, Is.EqualTo(host.Clock.UtcNow));
            Assert.That(stored.ResponseFileKey, Is.Not.Null.And.Not.EqualTo("send-bill-async.xml"), "The GetStatusZip body is kept.");
            foreach (var document in documents)
            {
                var failed = await host.DocumentAsync(document.Id);
                Assert.That((failed.Status, failed.DianStatusCode, failed.DianStatusDescription),
                    Is.EqualTo((DocumentStatus.Failed, (string?)"2", (string?)BatchReplies.NotAuthorizedDescription)), "Failed, never a DIAN verdict.");
            }

            Assert.That((await host.MessagesAsync(issuer.CompanyId, OutboxMessageTypes.PollDocumentBatchStatus)).Select(poll => poll.Status),
                Is.EqualTo(new[] { OutboxStatus.Done }), "GetStatusZip is not asked again.");
            Assert.That(notice.Type, Is.EqualTo(BatchNotificationTypes.Failed));
            Assert.That(notice.Body, Does.Contain("Envíos por lote asíncrono"));
            Assert.That(host.Logs.Entries, Has.Some.StartsWith("Warning").And.Contains($"Batch {batch.Id} was refused by the DIAN: the company is not authorized to send batches"));
        });
    }

    /// <summary>A batch SendBillAsync already took (its ZipKey kept) with two documents waiting in Sent and its first GetStatusZip queued.</summary>
    private static async Task<(DocumentBatch Batch, List<Document> Documents)> SentBatchAsync(DianSendHost host, TestIssuer issuer)
    {
        var documents = new List<Document>
        {
            await host.CreateDocumentAsync(issuer, status: DocumentStatus.Sent, sentAt: host.Clock.UtcNow),
            await host.CreateDocumentAsync(issuer, status: DocumentStatus.Sent, sentAt: host.Clock.UtcNow),
        };
        var batch = new DocumentBatch
        {
            Id = Guid.CreateVersion7(),
            CompanyId = issuer.CompanyId,
            Name = $"lote-{Guid.NewGuid():N}"[..20],
            Status = DocumentBatchStatus.Queued,
            ZipFileName = "z000000000000026000000001.zip",
            Entries = [.. documents.Select((document, index) => new DocumentBatchEntry { DocumentId = document.Id, FileName = $"fv00000000000002600000000{index + 1}.xml" })],
            ErrorMessages = ["Mensaje inicial del lote."],
            ResponseFileKey = "send-bill-async.xml",
        };
        batch.MarkSent(Guid.NewGuid().ToString(), host.Clock.UtcNow);

        await using var scope = host.OpenScope();
        var db = scope.ServiceProvider.GetRequiredService<ImpiFactDbContext>();
        db.Add(batch);
        await db.SaveChangesAsync();
        await db.Set<Document>().IgnoreQueryFilters([QueryFilters.Tenant]).Where(row => documents.Select(document => document.Id).Contains(row.Id))
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.BatchId, batch.Id));
        await scope.ServiceProvider.GetRequiredService<IOutbox>().EnqueueAsync(
            OutboxMessageTypes.PollDocumentBatchStatus, new DocumentBatchPayload(batch.Id), issuer.CompanyId, null, CancellationToken.None);
        await db.SaveChangesAsync();
        return (batch, documents);
    }

    private static async Task<DocumentBatch> BatchAsync(DianSendHost host, Guid id)
    {
        await using var scope = host.OpenScope();
        return await scope.ServiceProvider.GetRequiredService<ImpiFactDbContext>().Set<DocumentBatch>()
            .IgnoreQueryFilters([QueryFilters.Tenant]).AsNoTracking().SingleAsync(row => row.Id == id);
    }
}
