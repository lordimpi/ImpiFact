using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Documents;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Features.Companies.UpsertResolution;

/// <summary>
/// Crea o actualiza la resolución en el ambiente actual de la familia de su tipo de documento (como
/// <c>updateOrCreate</c> del PHP, por tipo, número, prefijo y ambiente) y la deja activa. Con
/// <c>delete_all_type_resolutions</c> el PHP borraba las demás del mismo tipo y ambiente; aquí quedan inactivas,
/// porque los documentos ya emitidos pueden apuntar a ellas. Además deja listo el consecutivo de la resolución
/// (<c>numbering_sequences</c>): empieza en el <c>from</c> del rango y, si la resolución ya existía y su rango
/// empieza ahora más arriba, avanza hasta ahí; nunca baja.
/// </summary>
/// <remarks>
/// Brecha del modelo: <c>resolution_number</c> y <c>resolution_date</c> son obligatorios en la tabla, pero el PHP
/// los deja vacíos en las resoluciones que no son de factura (por ejemplo las de notas crédito). Mientras el modelo
/// no los haga opcionales se guardan un número vacío y la fecha de hoy en Colombia.
/// <para>
/// Auditoría (fase 7b, S3.4): <c>company.resolution_created</c> con los datos de la resolución nueva o
/// <c>company.resolution_updated</c> con los campos que cambiaron; si nada cambió, no queda registro. La clave técnica
/// nunca va: solo <c>technical_key_changed</c>. Las otras resoluciones que quedan inactivas van en
/// <c>deactivated_resolution_ids</c>. El parámetro <paramref name="audit"/> es opcional solo para las pruebas que arman el
/// caso de uso a mano.
/// </para>
/// </remarks>
internal sealed class UpsertResolutionHandler(
    ICompanyRepository companies, INumberingSequences numbering, ITenantContext tenant, IAuditTrail? audit = null)
    : IHandler<UpsertResolutionCommand, ResolutionSavedResponse>
{
    public async Task<Result<ResolutionSavedResponse>> HandleAsync(UpsertResolutionCommand request, CancellationToken ct)
    {
        var own = await CompanyAccess.OwnCompanyAsync(companies, tenant, request.Nit, ct);
        if (!own.IsSuccess)
        {
            return own.Error;
        }

        var companyId = own.Value.Id;
        var documentTypeId = request.TypeDocumentId!.Value;
        var environments = await companies.GetEnvironmentsAsync(companyId, ct);
        var typeEnvironmentId = Environments.CurrentFor(environments, Environments.KindOf(documentTypeId));
        var number = string.IsNullOrEmpty(request.Resolution) ? null : request.Resolution;
        var prefix = string.IsNullOrEmpty(request.Prefix) ? null : request.Prefix;

        var existing = await companies.GetResolutionsAsync(companyId, documentTypeId, typeEnvironmentId, ct);
        var resolution = existing.FirstOrDefault(row => row.ResolutionNumber == number && row.Prefix == prefix);
        var created = resolution is null;
        var before = resolution is null ? new Dictionary<string, object?>() : CompanyAudit.ResolutionData(resolution);
        var technicalKeyBefore = resolution?.TechnicalKey;
        var deactivated = new List<Guid>();
        if (resolution is null)
        {
            // El id se fija aquí, antes de guardar, porque la clave del consecutivo lo incluye.
            resolution = new Resolution
            {
                Id = Guid.CreateVersion7(),
                CompanyId = companyId,
                DocumentTypeId = documentTypeId,
                TypeEnvironmentId = typeEnvironmentId,
                Prefix = prefix,
                ResolutionNumber = number,
            };
            companies.Add(resolution);
        }

        if (request.DeleteAllTypeResolutions == true)
        {
            foreach (var other in existing.Where(row => !ReferenceEquals(row, resolution)))
            {
                if (other.IsActive)
                {
                    deactivated.Add(other.Id);
                }

                other.IsActive = false;
            }
        }

        resolution.ResolutionDate = UpsertResolutionValidator.ParseDate(request.ResolutionDate);
        resolution.TechnicalKey = request.TechnicalKey;
        resolution.RangeFrom = request.From!.Value;
        resolution.RangeTo = request.To!.Value;
        resolution.ValidFrom = UpsertResolutionValidator.ParseDate(request.DateFrom);
        resolution.ValidTo = UpsertResolutionValidator.ParseDate(request.DateTo);
        resolution.IsActive = true;
        await numbering.OpenForResolutionAsync(companyId, resolution.Id, resolution.RangeFrom, ct);
        Record(companyId, resolution, created, before, technicalKeyBefore, deactivated);

        return new ResolutionSavedResponse { Resolution = CompanyMapper.Map<ResolutionResponse>(resolution) };
    }

    private void Record(
        Guid companyId, Resolution resolution, bool created, Dictionary<string, object?> before, string? technicalKeyBefore, List<Guid> deactivated)
    {
        var changes = AuditChanges.Diff(before, CompanyAudit.ResolutionData(resolution)) ?? new JsonObject();
        if ((created && resolution.TechnicalKey is not null) || (!created && resolution.TechnicalKey != technicalKeyBefore))
        {
            changes["technical_key_changed"] = true;
        }

        if (deactivated.Count > 0)
        {
            changes["deactivated_resolution_ids"] = new JsonArray([.. deactivated.Select(id => JsonValue.Create(id.ToString()))]);
        }

        if (changes.Count > 0)
        {
            audit?.Record(new AuditEntry(
                created ? AuditActions.CompanyResolutionCreated : AuditActions.CompanyResolutionUpdated,
                AuditEntityTypes.Resolution,
                resolution.Id.ToString(),
                companyId,
                changes));
        }
    }
}
