using System.Text.Json;
using System.Text.Json.Nodes;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Documents;

namespace ImpiFact.Application.Features.Documents;

/// <summary>
/// Familia del plan de un documento ya guardado (fase 7b, S2.1), la que se cuenta cuando la DIAN lo acepta: la de su tipo
/// (<see cref="DocumentFamilies.Of"/>), salvo la factura del sector salud, que la emisión guarda con la variante
/// <c>health</c> en <c>documents.extensions</c> y consume el cupo de <see cref="DocumentKind.HealthInvoice"/>. Es la
/// misma regla que la emisión aplica antes de emitir con <c>IssueSpec.HealthOf</c>.
/// </summary>
internal static class DocumentPlanFamily
{
    /// <summary>Valor de <c>extensions.variant</c> de la factura del sector salud (<c>DocumentGraphBuilder</c>).</summary>
    public const string HealthVariant = "health";

    public static DocumentKind Of(Document document) =>
        PlanFamilies.Of(DocumentFamilies.Of(document.DocumentTypeId), IsHealthSector(document.Extensions));

    private static bool IsHealthSector(JsonObject? extensions) =>
        extensions?["variant"] is JsonValue variant && variant.GetValueKind() == JsonValueKind.String
        && variant.GetValue<string>() == HealthVariant;
}
