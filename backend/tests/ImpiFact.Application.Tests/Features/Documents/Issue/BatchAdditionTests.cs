using ImpiFact.Domain.Documents;

namespace ImpiFact.Application.Tests.Features.Documents.Issue;

/// <summary>
/// An addition to a batch claims the batch row before numbering (end-of-7a verification: additions at the same time got
/// 409 <c>persistence.conflict</c>); the integration tests prove the claim against the database.
/// </summary>
public sealed class BatchAdditionTests
{
    [Test]
    public async Task An_addition_claims_the_batch_before_it_is_issued_and_counts_itself_once()
    {
        using var harness = IssueHarness.Create();
        var batch = NewBatch(harness);

        var result = await harness.IssueAsync("invoice", IssueHarness.GoldenInput(IssueHarness.FirstInvoice), batchId: batch.Id);

        Assert.That(result.IsSuccess, Is.True, result.IsSuccess ? "" : result.Error.Message);
        Assert.Multiple(() =>
        {
            Assert.That(harness.Batches.Claimed, Is.EqualTo(new[] { batch.Id }));
            Assert.That(batch.DocumentCount, Is.EqualTo(1));
            Assert.That(harness.SingleGraph.Document.BatchId, Is.EqualTo((Guid?)batch.Id));
        });
    }

    [Test]
    public async Task A_batch_that_keeps_changing_answers_409_batch_busy_and_issues_nothing()
    {
        using var harness = IssueHarness.Create();
        var batch = NewBatch(harness);
        harness.Batches.ClaimSucceeds = false;

        var result = await harness.IssueAsync("invoice", IssueHarness.GoldenInput(IssueHarness.FirstInvoice), batchId: batch.Id);

        Assert.That(result.IsSuccess, Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo("batch.busy"));
            Assert.That(result.Error.Type, Is.EqualTo(Abstractions.Results.ErrorType.Conflict));
            Assert.That(result.Error.Message,
                Is.EqualTo("Otras solicitudes están cambiando este lote al mismo tiempo y el documento no se agregó. Intente de nuevo."));
            Assert.That(harness.Db.Graphs, Is.Empty, "Nothing was numbered or signed.");
            Assert.That(batch.DocumentCount, Is.Zero);
        });
    }

    [Test]
    public async Task A_full_batch_refuses_the_addition_without_claiming_it()
    {
        using var harness = IssueHarness.Create();
        var batch = NewBatch(harness);
        for (var index = 0; index < DocumentBatch.MaxDocuments; index++)
        {
            batch.Add(1);
        }

        var result = await harness.IssueAsync("invoice", IssueHarness.GoldenInput(IssueHarness.FirstInvoice), batchId: batch.Id);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error.Code, Is.EqualTo("batch.full"));
            Assert.That(harness.Batches.Claimed, Is.Empty);
            Assert.That(harness.Db.Graphs, Is.Empty);
        });
    }

    private static DocumentBatch NewBatch(IssueHarness harness)
    {
        var batch = new DocumentBatch { Id = Guid.CreateVersion7(), CompanyId = harness.CompanyId, Name = "lote-prueba" };
        harness.Batches.Rows.Add(batch);
        return batch;
    }
}
