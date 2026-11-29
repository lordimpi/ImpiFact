using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Features.Companies;

/// <summary>
/// Lo que el rastro de auditoría (fase 7b, S3.4) guarda de la configuración de una empresa: pares «campo: valor» con los
/// nombres de la solicitud, para comparar el antes y el después (<c>AuditChanges.Diff</c>). Nunca entra un secreto: del
/// PIN del software y de la clave técnica de la resolución solo queda una marca de que cambiaron.
/// </summary>
internal static class CompanyAudit
{
    /// <summary>Los datos de la empresa que cambian el alta y la actualización, con sus responsabilidades ordenadas.</summary>
    public static Dictionary<string, object?> Data(Company company, IEnumerable<int> liabilityIds) => new()
    {
        ["dv"] = company.Dv,
        ["business_name"] = company.Name,
        ["email"] = company.Email,
        ["phone"] = company.Phone,
        ["address"] = company.Address,
        ["merchant_registration"] = company.MerchantRegistration,
        ["municipality_id"] = company.MunicipalityId,
        ["type_document_identification_id"] = company.TypeDocumentIdentificationId,
        ["type_organization_id"] = company.TypeOrganizationId,
        ["type_regime_id"] = company.TypeRegimeId,
        ["tax_id"] = company.TaxId,
        ["language_id"] = company.LanguageId,
        ["country_id"] = company.CountryId,
        ["type_currency_id"] = company.TypeCurrencyId,
        ["type_operation_id"] = company.TypeOperationId,
        ["type_liability_ids"] = liabilityIds.Distinct().Order().ToArray(),
    };

    /// <summary>
    /// Los datos de una resolución con los nombres de la solicitud (<c>from</c>, <c>to</c>, <c>date_from</c>...). La clave
    /// técnica no va: el caso de uso pone <c>technical_key_changed</c> cuando cambia.
    /// </summary>
    public static Dictionary<string, object?> ResolutionData(Resolution resolution) => new()
    {
        ["type_document_id"] = resolution.DocumentTypeId,
        ["type_environment_id"] = resolution.TypeEnvironmentId,
        ["prefix"] = resolution.Prefix,
        ["resolution"] = resolution.ResolutionNumber,
        ["resolution_date"] = resolution.ResolutionDate,
        ["from"] = resolution.RangeFrom,
        ["to"] = resolution.RangeTo,
        ["date_from"] = resolution.ValidFrom,
        ["date_to"] = resolution.ValidTo,
        ["is_active"] = resolution.IsActive,
    };

    /// <summary>Los datos del software de una familia en un ambiente, sin el PIN ni su cifrado.</summary>
    public static Dictionary<string, object?> SoftwareData(CompanySoftware software) => new()
    {
        ["software_id"] = software.SoftwareIdentifier,
        ["url"] = software.DianUrl,
        ["test_set_id"] = software.TestSetId,
    };

    /// <summary>Nombre estable de la familia de documentos en los registros (<c>invoice</c>, <c>support_document</c>...).</summary>
    public static string Kind(DocumentKind kind) => kind switch
    {
        DocumentKind.Invoice => "invoice",
        DocumentKind.Payroll => "payroll",
        DocumentKind.EquivalentDocument => "equivalent_document",
        DocumentKind.SupportDocument => "support_document",
        DocumentKind.Events => "events",
        _ => kind.ToString().ToLowerInvariant(),
    };
}
