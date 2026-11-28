using System.Text;
using ImpiFact.Application.Abstractions.Documents;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Application.Features.Documents.Queries.GetDocument;
using ImpiFact.Domain.Documents;

namespace ImpiFact.Application.Tests.Features.Documents;

/// <summary>
/// The payment form of an own accepted invoice, read from its signed XML, so the panel can explain that the RADIAN
/// events (the 034 of the seller included) do not apply to a cash invoice (DIAN rule LGC62).
/// </summary>
public sealed class DocumentPaymentFormTests
{
    private readonly Guid _companyId = Guid.CreateVersion7();
    private FakeDocumentReads _reads = null!;
    private FakeDocumentFileReads _files = null!;

    [SetUp]
    public void SetUp()
    {
        _reads = new FakeDocumentReads();
        _files = new FakeDocumentFileReads();
    }

    [TestCase("1", 1)]
    [TestCase("2", 2)]
    public async Task The_detail_of_an_accepted_invoice_carries_the_payment_form_of_its_signed_xml(string paymentMeansId, int expected)
    {
        var header = Add(DocumentSamples.Summary(number: 1));
        _files.Files[(header.Id, DocumentFileKind.SignedXml)] = Encoding.UTF8.GetBytes(Invoice(paymentMeansId));

        var byId = await new GetDocumentHandler(_reads, _files, new FakeDocumentTenant(_companyId))
            .HandleAsync(new GetDocumentQuery(header.Id), CancellationToken.None);
        var byCufe = await new GetDocumentByCufeHandler(_reads, _files, new FakeDocumentTenant(_companyId))
            .HandleAsync(new GetDocumentByCufeQuery(header.Cufe!), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(byId.Value.PaymentFormId, Is.EqualTo(expected));
            Assert.That(byCufe.Value.PaymentFormId, Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task The_payment_form_is_unknown_without_the_signed_xml_or_outside_accepted_invoices()
    {
        var withoutXml = Add(DocumentSamples.Summary(number: 2));
        var rejected = Add(DocumentSamples.Summary(number: 3, status: DocumentStatus.Rejected));
        var creditNote = Add(DocumentSamples.Summary(typeId: 4, number: 4));
        _files.Files[(rejected.Id, DocumentFileKind.SignedXml)] = Encoding.UTF8.GetBytes(Invoice("1"));
        _files.Files[(creditNote.Id, DocumentFileKind.SignedXml)] = Encoding.UTF8.GetBytes(Invoice("1"));
        var handler = new GetDocumentHandler(_reads, _files, new FakeDocumentTenant(_companyId));

        var results = new List<int?>();
        foreach (var id in new[] { withoutXml.Id, rejected.Id, creditNote.Id })
        {
            results.Add((await handler.HandleAsync(new GetDocumentQuery(id), CancellationToken.None)).Value.PaymentFormId);
        }

        Assert.That(results, Is.EqualTo(new int?[] { null, null, null }));
        Assert.That(_files.Reads, Is.EqualTo(new[] { withoutXml.Id }), "Only accepted invoices read their XML.");
    }

    [Test]
    public async Task The_detail_still_answers_when_the_stored_signed_xml_is_missing()
    {
        var header = Add(DocumentSamples.Summary(number: 5));
        _files.Missing.Add(header.Id);

        var result = await new GetDocumentHandler(_reads, _files, new FakeDocumentTenant(_companyId))
            .HandleAsync(new GetDocumentQuery(header.Id), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Value.PaymentFormId, Is.Null);
        });
    }

    private DocumentSummary Add(DocumentSummary header)
    {
        _reads.Details.Add(new DocumentDetail(
            header, "CUFE-SHA384", null, null, 10, null, null, null, null, null, null, null, null, null, null, null, [], []));
        return header;
    }

    private static string Invoice(string paymentMeansId) => $"""
        <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
          <cac:PaymentMeans><cbc:ID>{paymentMeansId}</cbc:ID></cac:PaymentMeans>
        </Invoice>
        """;
}

/// <summary>Files of the documents prepared by the test; records which documents were read.</summary>
public sealed class FakeDocumentFileReads : IDocumentFileReads
{
    public Dictionary<(Guid DocumentId, DocumentFileKind Kind), byte[]> Files { get; } = [];

    public List<Guid> Reads { get; } = [];

    /// <summary>Documents whose file row exists but whose stored file is gone: reading it throws.</summary>
    public HashSet<Guid> Missing { get; } = [];

    public Task<byte[]?> ReadLatestAsync(Guid companyId, Guid documentId, DocumentFileKind kind, CancellationToken ct)
    {
        Reads.Add(documentId);
        if (Missing.Contains(documentId))
        {
            throw new BlobNotFoundException($"{companyId}/{documentId}");
        }

        return Task.FromResult(Files.GetValueOrDefault((documentId, kind)));
    }
}
