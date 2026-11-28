using System.Text;
using ImpiFact.Application.Abstractions.Documents;
using ImpiFact.Application.Features.Documents.Issue;
using ImpiFact.Application.Features.Documents.Radian;
using ImpiFact.Application.Tests.Features.Documents.Issue;
using ImpiFact.Domain.Documents;
using Microsoft.Extensions.Logging.Abstractions;

namespace ImpiFact.Application.Tests.Features.Documents.Radian;

/// <summary>
/// The payment form of a received invoice, read from its stored XML: the buyer's RADIAN events only apply to a credit
/// invoice (DIAN rule LGC62, «La factura referenciada no es de tipo crédito»), so the panel and the API refuse them on a
/// cash one. When the XML says nothing, nothing is blocked.
/// </summary>
public sealed class ReceivedDocumentPaymentFormTests
{
    private const string CacNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private const string CbcNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    private readonly Guid _companyId = Guid.CreateVersion7();
    private FakeRadianStore _store = null!;

    [SetUp]
    public void SetUp() => _store = new FakeRadianStore();

    [TestCase("2", 2)]
    [TestCase("1", 1)]
    public async Task The_detail_carries_the_payment_form_of_the_stored_xml(string paymentMeansId, int expected)
    {
        var document = Received(Invoice(paymentMeansId));

        var result = await new GetReceivedDocumentHandler(_store, new FakeDocumentTenant(_companyId))
            .HandleAsync(new GetReceivedDocumentQuery(document.Id), CancellationToken.None);

        Assert.That(result.Value.PaymentFormId, Is.EqualTo(expected));
    }

    [Test]
    public async Task The_payment_form_is_read_from_the_invoice_inside_an_attached_document()
    {
        var attached = $"""
            <AttachedDocument xmlns="urn:oasis:names:specification:ubl:schema:xsd:AttachedDocument-2" xmlns:cac="{CacNs}" xmlns:cbc="{CbcNs}">
              <cac:Attachment><cac:ExternalReference><cbc:Description><![CDATA[{Invoice("1")}]]></cbc:Description></cac:ExternalReference></cac:Attachment>
            </AttachedDocument>
            """;
        var document = Received(attached);

        var result = await new GetReceivedDocumentHandler(_store, new FakeDocumentTenant(_companyId))
            .HandleAsync(new GetReceivedDocumentQuery(document.Id), CancellationToken.None);

        Assert.That(result.Value.PaymentFormId, Is.EqualTo(1));
    }

    [Test]
    public async Task Without_its_xml_the_payment_form_is_unknown()
    {
        var withoutKey = Received(null);
        var lostFile = Received(Invoice("2"));
        _store.Files.Clear();
        var handler = new GetReceivedDocumentHandler(_store, new FakeDocumentTenant(_companyId));

        var first = await handler.HandleAsync(new GetReceivedDocumentQuery(withoutKey.Id), CancellationToken.None);
        var second = await handler.HandleAsync(new GetReceivedDocumentQuery(lostFile.Id), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(first.Value.PaymentFormId, Is.Null);
            Assert.That(second.Value.PaymentFormId, Is.Null);
        });
    }

    [Test]
    public async Task An_event_on_a_cash_invoice_is_refused_before_calling_the_dian()
    {
        var document = Received(Invoice("1"));
        var issuers = new FakeIssuerContextReads();

        var result = await SendHandler(issuers).HandleAsync(
            new SendReceivedDocumentEventCommand(document.Id, new SendEventBody { EventCode = "030" }), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error, Is.EqualTo(RadianErrors.NotACreditInvoice));
            Assert.That(result.Error.Type, Is.EqualTo(Abstractions.Results.ErrorType.Validation), "Answered as 422.");
            Assert.That(result.Error.Message, Is.EqualTo(
                "Los eventos RADIAN solo aplican a facturas a crédito. Esta factura es de contado, así que la DIAN los rechazaría " +
                "(regla LGC62)."));
            Assert.That(issuers.Requests, Is.Empty, "Neither the company nor the DIAN were reached.");
            Assert.That(_store.Events, Is.Empty);
        });
    }

    [TestCase("2")]
    [TestCase(null)]
    public async Task An_event_on_a_credit_invoice_or_without_xml_goes_on_as_before(string? paymentMeansId)
    {
        var document = Received(paymentMeansId is null ? null : Invoice(paymentMeansId));
        var issuers = new FakeIssuerContextReads();

        var result = await SendHandler(issuers).HandleAsync(
            new SendReceivedDocumentEventCommand(document.Id, new SendEventBody { EventCode = "030" }), CancellationToken.None);

        Assert.Multiple(() =>
        {
            // The fake has no company: the next check after the payment form answers.
            Assert.That(result.Error, Is.EqualTo(IssueErrors.CompanyInactive));
            Assert.That(issuers.Requests, Is.Not.Empty);
        });
    }

    private SendReceivedDocumentEventHandler SendHandler(FakeIssuerContextReads issuers) => new(
        new FakeDocumentTenant(_companyId), _store, issuers, null!, null!, null!, null!, null!, null!, null!, new FakeDocumentReads(),
        NullLogger<SendReceivedDocumentEventHandler>.Instance);

    private ReceivedDocument Received(string? xml)
    {
        var id = Guid.CreateVersion7();
        string? key = null;
        if (xml is not null)
        {
            key = $"received/{id}.xml";
            _store.Files[key] = Encoding.UTF8.GetBytes(xml);
        }

        var document = new ReceivedDocument
        {
            Id = id,
            CompanyId = _companyId,
            SupplierIdentificationNumber = "900000001",
            SupplierDv = "2",
            SupplierName = "PROVEEDOR SAS",
            DocumentTypeId = 1,
            Prefix = "SETP",
            Number = "SETP990000010",
            Cufe = "abc123",
            IssueDate = new DateOnly(2026, 11, 25),
            TypeEnvironmentId = 2,
            XmlFileKey = key,
        };
        _store.Received.Add(document);
        return document;
    }

    private static string Invoice(string paymentMeansId) => $"""
        <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="{CacNs}" xmlns:cbc="{CbcNs}">
          <cbc:ID>SETP990000010</cbc:ID>
          <cac:PaymentMeans><cbc:ID>{paymentMeansId}</cbc:ID><cbc:PaymentMeansCode>10</cbc:PaymentMeansCode></cac:PaymentMeans>
        </Invoice>
        """;

    private sealed class FakeRadianStore : IRadianStore
    {
        public List<ReceivedDocument> Received { get; } = [];

        public List<DocumentEvent> Events { get; } = [];

        public Dictionary<string, byte[]> Files { get; } = [];

        public Task<ReceivedDocument?> FindReceivedAsync(Guid companyId, Guid id, CancellationToken ct) =>
            Task.FromResult(Received.SingleOrDefault(row => row.CompanyId == companyId && row.Id == id));

        public Task<ReceivedDocument?> FindReceivedByCufeAsync(Guid companyId, string cufe, CancellationToken ct) =>
            Task.FromResult(Received.SingleOrDefault(row => row.CompanyId == companyId && row.Cufe == cufe));

        public Task<IReadOnlyList<ReceivedDocument>> ListReceivedAsync(ReceivedDocumentFilter filter, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ReceivedDocument>>(Received.Where(row => row.CompanyId == filter.CompanyId).ToList());

        public Task<long> CountReceivedAsync(ReceivedDocumentFilter filter, CancellationToken ct) =>
            Task.FromResult((long)Received.Count(row => row.CompanyId == filter.CompanyId));

        public void AddReceived(ReceivedDocument document) => Received.Add(document);

        public Task<IReadOnlyList<DocumentEvent>> EventsOfReceivedAsync(Guid companyId, Guid receivedDocumentId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DocumentEvent>>(Events.Where(e => e.ReceivedDocumentId == receivedDocumentId).ToList());

        public Task<IReadOnlyList<DocumentEvent>> EventsOfReceivedAsync(
            Guid companyId, IReadOnlyCollection<Guid> receivedDocumentIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DocumentEvent>>(
                Events.Where(e => e.ReceivedDocumentId is { } id && receivedDocumentIds.Contains(id)).ToList());

        public Task<IReadOnlyList<DocumentEvent>> EventsOfDocumentAsync(Guid companyId, Guid documentId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DocumentEvent>>(Events.Where(e => e.DocumentId == documentId).ToList());

        public void AddEvent(DocumentEvent documentEvent) => Events.Add(documentEvent);

        public Task<string> PutFileAsync(Guid companyId, Guid ownerId, byte[] content, string contentType, string extension, CancellationToken ct)
        {
            var key = $"{ownerId}{extension}";
            Files[key] = content;
            return Task.FromResult(key);
        }

        public Task<byte[]?> ReadFileAsync(Guid companyId, string key, CancellationToken ct) =>
            Task.FromResult(Files.GetValueOrDefault(key));
    }
}
