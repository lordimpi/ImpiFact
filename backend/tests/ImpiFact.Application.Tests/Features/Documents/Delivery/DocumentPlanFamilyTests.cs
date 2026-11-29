using System.Text.Json.Nodes;
using ImpiFact.Application.Features.Documents;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Documents;

namespace ImpiFact.Application.Tests.Features.Documents.Delivery;

/// <summary>
/// The plan family a document counts in when the DIAN accepts it (phase 7b, S2.1): the health-sector invoice (variant
/// <c>health</c> in <c>documents.extensions</c>) counts in the HealthInvoice quota; its notes and every other invoice stay in
/// the invoice family, and the other families are those of their type.
/// </summary>
public sealed class DocumentPlanFamilyTests
{
    [TestCase(1, "health", DocumentKind.HealthInvoice)]
    [TestCase(1, null, DocumentKind.Invoice)]
    [TestCase(1, "aiu", DocumentKind.Invoice)]
    [TestCase(4, null, DocumentKind.Invoice)]
    [TestCase(5, null, DocumentKind.Invoice)]
    [TestCase(DocumentFamilies.SupportDocumentType, "support_document", DocumentKind.SupportDocument)]
    [TestCase(DocumentFamilies.SupportDocumentAdjustmentNoteType, "support_document_adjustment_note", DocumentKind.SupportDocument)]
    public void A_document_counts_in_the_family_of_its_type_and_variant(int documentTypeId, string? variant, DocumentKind expected)
    {
        var document = new Document
        {
            Id = Guid.CreateVersion7(),
            CompanyId = Guid.CreateVersion7(),
            DocumentTypeId = documentTypeId,
            FullNumber = "SETP990000001",
            CustomerSnapshot = new CustomerSnapshot { IdentificationNumber = "222222222222", Name = "Consumidor final" },
            Extensions = variant is null ? null : new JsonObject { ["variant"] = variant },
        };

        Assert.That(DocumentPlanFamily.Of(document), Is.EqualTo(expected));
    }
}
