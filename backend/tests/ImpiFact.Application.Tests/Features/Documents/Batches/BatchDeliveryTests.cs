using ImpiFact.Application.Features.Documents.Batches;
using ImpiFact.Dian.Soap;
using ImpiFact.Domain.Documents;

namespace ImpiFact.Application.Tests.Features.Documents.Batches;

/// <summary>
/// Which results of a GetStatusZip answer name no document of the batch: those are an answer about the whole ZIP (for
/// example «Batch en proceso de validación.») and are kept on the batch instead of being dropped.
/// </summary>
public sealed class BatchDeliveryTests
{
    private const string InProcess = "Batch en proceso de validación.";

    [Test]
    public void A_result_without_code_nor_file_names_no_document()
    {
        var (batch, documents) = Batch();
        var answer = Result(null, null, InProcess);

        Assert.That(BatchDelivery.UnmatchedResults([answer], documents, batch), Is.EqualTo(new[] { answer }));
    }

    [Test]
    public void Results_named_by_the_code_or_by_the_file_with_or_without_extension_name_a_document()
    {
        var (batch, documents) = Batch();
        var byCode = Result($" {documents[0].Cufe!.ToUpperInvariant()} ", null, "Procesado Correctamente.");
        var byFile = Result(null, "fv0000000001", "Procesado Correctamente.");
        var byFullName = Result(null, "FV0000000001.XML", "Procesado Correctamente.");

        Assert.That(BatchDelivery.UnmatchedResults([byCode, byFile, byFullName], documents, batch), Is.Empty);
    }

    [Test]
    public void Only_the_results_that_name_no_document_are_returned_in_their_order()
    {
        var (batch, documents) = Batch();
        var unknownCode = Result("abc", null, "Documento desconocido.");
        var named = Result(documents[1].Cufe, null, "Procesado Correctamente.");
        var unknownFile = Result(null, "fv9999", "Otro archivo.");

        Assert.That(BatchDelivery.UnmatchedResults([unknownCode, named, unknownFile], documents, batch), Is.EqualTo(new[] { unknownCode, unknownFile }));
    }

    private static (DocumentBatch Batch, List<Document> Documents) Batch()
    {
        var documents = new List<Document> { Document("cufe-one"), Document("cufe-two") };
        var batch = new DocumentBatch
        {
            Id = Guid.NewGuid(),
            Name = "lote",
            Entries = [new DocumentBatchEntry { DocumentId = documents[0].Id, FileName = "fv0000000001.xml" }],
        };
        return (batch, documents);
    }

    private static Document Document(string cufe) => new()
    {
        Id = Guid.NewGuid(),
        Prefix = "SETP",
        FullNumber = "SETP1",
        Cufe = cufe,
        CustomerSnapshot = new CustomerSnapshot { IdentificationNumber = "222222222222", Name = "Consumidor final" },
    };

    private static DianResult Result(string? key, string? file, string description) =>
        new(false, "2", description, null, [], key, file, null, null);
}
