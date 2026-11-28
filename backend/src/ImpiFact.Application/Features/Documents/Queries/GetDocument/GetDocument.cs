using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Documents;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Dian.Radian;
using ImpiFact.Domain.Documents;

namespace ImpiFact.Application.Features.Documents.Queries.GetDocument;

/// <summary><c>GET /api/v1/documents/{id}</c>: detalle de un documento de la empresa de la credencial.</summary>
public sealed record GetDocumentQuery(Guid Id);

/// <summary>
/// <c>GET /api/v1/documents/by-cufe/{cufe}</c>: detalle por CUFE o CUDE (códigos únicos de factura y de documento
/// electrónico), que son únicos dentro de la empresa.
/// </summary>
public sealed record GetDocumentByCufeQuery(string Cufe);

/// <summary>Un documento de otra empresa responde igual que uno que no existe: 404.</summary>
internal sealed class GetDocumentHandler(IDocumentReads reads, IDocumentFileReads files, ITenantContext tenant)
    : IHandler<GetDocumentQuery, DocumentDetailResponse>
{
    public async Task<Result<DocumentDetailResponse>> HandleAsync(GetDocumentQuery request, CancellationToken ct) =>
        tenant.CompanyId is { } companyId && await reads.FindByIdAsync(companyId, request.Id, ct) is { } detail
            ? await DocumentDetails.WithPaymentFormAsync(files, companyId, detail, ct)
            : DocumentErrors.NotFound;
}

internal sealed class GetDocumentByCufeHandler(IDocumentReads reads, IDocumentFileReads files, ITenantContext tenant)
    : IHandler<GetDocumentByCufeQuery, DocumentDetailResponse>
{
    public async Task<Result<DocumentDetailResponse>> HandleAsync(GetDocumentByCufeQuery request, CancellationToken ct) =>
        tenant.CompanyId is { } companyId && await reads.FindByCufeAsync(companyId, request.Cufe, ct) is { } detail
            ? await DocumentDetails.WithPaymentFormAsync(files, companyId, detail, ct)
            : DocumentErrors.NotFound;
}

internal static class DocumentDetails
{
    /// <summary>Facturas que admiten eventos RADIAN: nacional, exportación, contingencia y tipo 04.</summary>
    private static readonly int[] InvoiceTypes = [1, 2, 3, 12];

    /// <summary>
    /// El detalle con la forma de pago de su XML firmado, que solo se lee en una factura aceptada (las únicas con
    /// eventos RADIAN).
    /// </summary>
    public static async Task<DocumentDetailResponse> WithPaymentFormAsync(
        IDocumentFileReads files, Guid companyId, DocumentDetail detail, CancellationToken ct)
    {
        var response = DocumentMapping.Detail(detail);
        var header = detail.Header;
        if (!InvoiceTypes.Contains(header.DocumentTypeId)
            || header.Status is not (DocumentStatus.Accepted or DocumentStatus.AcceptedWithWarnings))
        {
            return response;
        }

        byte[]? xml;
        try
        {
            xml = await files.ReadLatestAsync(companyId, header.Id, DocumentFileKind.SignedXml, ct);
        }
        catch (BlobNotFoundException)
        {
            // The file row exists but its stored file is gone: the payment form is unknown, the detail still answers.
            return response;
        }

        return xml is null ? response : response with { PaymentFormId = ReceivedInvoiceReader.PaymentFormOf(xml) };
    }
}

internal sealed class GetDocumentByCufeQueryValidator : AbstractValidator<GetDocumentByCufeQuery>
{
    /// <summary>Largo de la columna <c>documents.cufe</c>.</summary>
    public const int MaxLength = 96;

    public GetDocumentByCufeQueryValidator()
    {
        RuleFor(query => query.Cufe)
            .Cascade(CascadeMode.Stop)
            .Must(cufe => !string.IsNullOrWhiteSpace(cufe)).WithMessage(QueryMessages.Required("cufe"))
            .MaximumLength(MaxLength).WithMessage(QueryMessages.MaxLength("cufe", MaxLength))
            .OverridePropertyName("cufe");
    }
}
