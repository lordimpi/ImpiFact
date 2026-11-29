using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;
using ImpiFact.Domain.Masters;

namespace ImpiFact.Application.Features.Companies.CreateCompany;

/// <summary>
/// Crea la empresa o, si su NIT ya existe, la actualiza (idempotente, como el PHP). Al crearla agrega sus ambientes
/// (habilitación salvo que la solicitud diga otra cosa), sus responsabilidades fiscales, el cliente por defecto y su
/// primera API key, que se devuelve en texto claro esta única vez.
/// </summary>
/// <remarks>
/// El PHP devolvía como <c>token</c> un <c>sha256(NIT)</c> que cualquiera podía calcular («php-rules» 5.1.2). Aquí
/// el <c>token</c> es una API key aleatoria de la empresa con los alcances de una integración (emitir y consultar
/// documentos y cambiar su configuración); de ella solo se guarda el resumen.
/// <para>
/// Auditoría (fase 7b, S3.4): el alta deja <c>company.created</c> con los datos de la empresa y <c>api_key.created</c>
/// con el nombre y los alcances de la primera llave (nunca su texto ni su resumen); la actualización deja
/// <c>company.updated</c> con lo que cambió. El parámetro <paramref name="audit"/> es opcional solo para las pruebas que
/// arman el caso de uso a mano.
/// </para>
/// </remarks>
internal sealed class CreateCompanyHandler(
    ICompanyRepository companies, ITenantContext tenant, IApiKeyGenerator apiKeys, IApiKeyStore apiKeyStore, IAuditTrail? audit = null)
    : IHandler<CreateCompanyCommand, CompanySavedResponse>
{
    /// <summary>
    /// Cliente por defecto del PHP (<c>ConfigurationController.php</c>, <c>store</c>): «2222222222», «Cliente por
    /// Defecto», con el correo de la empresa. El modelo de datos propone el consumidor final «222222222222»; se sigue al
    /// PHP por paridad. El tipo de documento, que el PHP no fija, es la cédula de ciudadanía (código DIAN 13, como dice el
    /// modelo), que en el catálogo <c>type_document_identifications</c> tiene el id 3.
    /// </summary>
    internal const string DefaultCustomerNumber = "2222222222";

    internal const string DefaultCustomerName = "Cliente por Defecto";

    internal const int DefaultCustomerDocumentType = 3;

    internal const string InitialApiKeyName = "Llave inicial";

    // La plataforma es una API key de plataforma, un proceso interno o un usuario platform_admin del panel: este último
    // trae platform:* en su JWT firmado y ninguna empresa activa (Arquitectura detallada, sección 9.2).
    private static bool IsPlatform(ITenantContext tenant) =>
        tenant.Actor is ActorType.Platform or ActorType.System
        || (tenant.Actor == ActorType.User && tenant.CompanyId is null && tenant.Scopes.Contains(ApiScopes.Platform));

    internal static readonly string[] InitialApiKeyScopes = [ApiScopes.DocumentsWrite, ApiScopes.DocumentsRead, ApiScopes.ConfigWrite];

    public async Task<Result<CompanySavedResponse>> HandleAsync(CreateCompanyCommand request, CancellationToken ct)
    {
        if (!IsPlatform(tenant))
        {
            return CompanyErrors.PlatformOnly;
        }

        var existing = await companies.FindByNitAsync(request.Nit!, ct);
        if (await companies.IsEmailTakenAsync(request.Email!, existing?.Id, ct))
        {
            return CompanyErrors.EmailTaken;
        }

        var liabilityIds = request.NormalizedLiabilityIds();
        if (existing is not null)
        {
            var before = await CompanyWriter.AuditDataAsync(companies, existing, ct);
            CompanyWriter.Apply(existing, request, CompanyWriter.TaxIdFor(request, existing.TaxId));
            await CompanyWriter.SyncLiabilitiesAsync(companies, existing.Id, liabilityIds, ct);
            CompanyWriter.RecordUpdate(audit, existing, before, liabilityIds);
            var environments = await companies.GetEnvironmentsAsync(existing.Id, ct);
            return new CompanySavedResponse { Created = false, Company = CompanyWriter.Response(existing, liabilityIds, environments) };
        }

        var company = CompanyWriter.NewCompany(request, CompanyWriter.TaxIdFor(request, currentTaxId: null));
        companies.Add(company);
        await CompanyWriter.SyncLiabilitiesAsync(companies, company.Id, liabilityIds, ct);
        var newEnvironments = InitialEnvironments(company.Id, request);
        foreach (var environment in newEnvironments)
        {
            companies.Add(environment);
        }

        companies.Add(new Customer
        {
            CompanyId = company.Id,
            IdentificationNumber = DefaultCustomerNumber,
            TypeDocumentIdentificationId = DefaultCustomerDocumentType,
            Name = DefaultCustomerName,
            Email = company.Email,
        });

        // La llave la guarda Identity, dueño de la tabla api_keys, a través de su puerto (regla 4: ningún módulo
        // escribe las tablas de otro). Se guarda en la misma transacción que la empresa.
        var key = apiKeys.Generate();
        var keyId = Guid.CreateVersion7();
        await apiKeyStore.AddAsync(
            new NewApiKey(keyId, company.Id, InitialApiKeyName, key.DisplayPrefix, key.Hash, InitialApiKeyScopes, ExpiresAt: null, tenant.UserId),
            ct);
        RecordCreation(company, liabilityIds, keyId);

        return new CompanySavedResponse
        {
            Created = true,
            Token = key.PlainText,
            Company = CompanyWriter.Response(company, liabilityIds, newEnvironments),
        };
    }

    private void RecordCreation(Company company, IReadOnlyList<int> liabilityIds, Guid keyId)
    {
        var data = new Dictionary<string, object?> { ["nit"] = company.IdentificationNumber };
        foreach (var (field, value) in CompanyAudit.Data(company, liabilityIds))
        {
            data[field] = value;
        }

        var companyId = company.Id.ToString();
        audit?.Record(new AuditEntry(AuditActions.CompanyCreated, AuditEntityTypes.Company, companyId, company.Id, AuditChanges.Of(data)));
        audit?.Record(new AuditEntry(AuditActions.ApiKeyCreated, AuditEntityTypes.ApiKey, keyId.ToString(), company.Id, AuditChanges.Of(
            new Dictionary<string, object?>
            {
                ["name"] = InitialApiKeyName,
                ["scopes"] = InitialApiKeyScopes,
                ["expires_at"] = null,
            })));
    }

    private static List<CompanyEnvironment> InitialEnvironments(Guid companyId, CreateCompanyCommand request) =>
    [
        Environment(companyId, DocumentKind.Invoice, request.TypeEnvironmentId),
        Environment(companyId, DocumentKind.Payroll, request.PayrollTypeEnvironmentId),
        Environment(companyId, DocumentKind.EquivalentDocument, request.EqdocsTypeEnvironmentId),
        Environment(companyId, DocumentKind.SupportDocument, request.SupportDocumentTypeEnvironmentId),
        Environment(companyId, DocumentKind.Events, request.EventTypeEnvironmentId),
    ];

    private static CompanyEnvironment Environment(Guid companyId, DocumentKind kind, int? typeEnvironmentId) => new()
    {
        CompanyId = companyId,
        DocumentKind = kind,
        TypeEnvironmentId = typeEnvironmentId ?? Environments.Habilitation,
    };
}
