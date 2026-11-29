using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Application.Features.Companies.CreateCompany;

namespace ImpiFact.Application.Features.Companies.UpdateCompany;

/// <summary>
/// Actualiza los datos de la empresa de la credencial con las mismas reglas y valores por defecto del alta. No toca
/// los ambientes ni crea llaves.
/// </summary>
/// <remarks>
/// Auditoría (fase 7b, S3.4): <c>company.updated</c> con los campos que cambiaron y su valor nuevo; si nada cambió, no
/// queda registro. El parámetro <paramref name="audit"/> es opcional solo para las pruebas que arman el caso de uso a mano.
/// </remarks>
internal sealed class UpdateCompanyHandler(ICompanyRepository companies, ITenantContext tenant, IAuditTrail? audit = null)
    : IHandler<UpdateCompanyCommand, CompanySavedResponse>
{
    public async Task<Result<CompanySavedResponse>> HandleAsync(UpdateCompanyCommand request, CancellationToken ct)
    {
        var own = await CompanyAccess.OwnCompanyAsync(companies, tenant, request.Nit, ct);
        if (!own.IsSuccess)
        {
            return own.Error;
        }

        var company = own.Value;
        if (await companies.IsEmailTakenAsync(request.Email!, company.Id, ct))
        {
            return CompanyErrors.EmailTaken;
        }

        var liabilityIds = request.NormalizedLiabilityIds();
        var before = await CompanyWriter.AuditDataAsync(companies, company, ct);
        CompanyWriter.Apply(company, request, CompanyWriter.TaxIdFor(request, company.TaxId));
        await CompanyWriter.SyncLiabilitiesAsync(companies, company.Id, liabilityIds, ct);
        CompanyWriter.RecordUpdate(audit, company, before, liabilityIds);
        var environments = await companies.GetEnvironmentsAsync(company.Id, ct);
        return new CompanySavedResponse { Created = false, Company = CompanyWriter.Response(company, liabilityIds, environments) };
    }
}
