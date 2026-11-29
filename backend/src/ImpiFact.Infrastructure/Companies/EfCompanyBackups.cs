using System.Runtime.CompilerServices;
using System.Text.Json;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;
using ImpiFact.Domain.Documents;
using ImpiFact.Domain.Masters;
using ImpiFact.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImpiFact.Infrastructure.Companies;

/// <summary>
/// Respaldos y su programación con EF Core (Entity Framework), siempre sin el filtro de tenant y con la empresa en el WHERE:
/// los usan la empresa, la plataforma (sin empresa en el contexto) y el Worker.
/// </summary>
internal sealed class EfCompanyBackups(ImpiFactDbContext db) : ICompanyBackups
{
    public Task<CompanyBackup?> FindAsync(Guid companyId, Guid backupId, CancellationToken ct) =>
        Backups().FirstOrDefaultAsync(backup => backup.CompanyId == companyId && backup.Id == backupId, ct);

    public Task<bool> HasActiveAsync(Guid companyId, CancellationToken ct) =>
        Backups().AnyAsync(
            backup => backup.CompanyId == companyId && (backup.Status == BackupStatus.Pending || backup.Status == BackupStatus.Processing), ct);

    public async Task<IReadOnlyList<CompanyBackup>> ListRecentAsync(Guid companyId, int limit, CancellationToken ct) =>
        await Backups().AsNoTracking()
            .Where(backup => backup.CompanyId == companyId)
            .OrderByDescending(backup => backup.CreatedAt)
            .ThenByDescending(backup => backup.Id)
            .Take(limit)
            .ToListAsync(ct);

    public Task<CompanyBackupSchedule?> GetScheduleAsync(Guid companyId, CancellationToken ct) =>
        Schedules().FirstOrDefaultAsync(schedule => schedule.CompanyId == companyId, ct);

    public async Task<IReadOnlyList<CompanyBackupSchedule>> ListDueSchedulesAsync(DateTimeOffset now, int limit, CancellationToken ct) =>
        await Schedules().AsNoTracking()
            .Where(schedule => schedule.Frequency != BackupFrequency.Off && schedule.NextRunAt != null && schedule.NextRunAt <= now)
            .OrderBy(schedule => schedule.NextRunAt)
            .Take(limit)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<CompanyBackup>> ListReadyAsync(CancellationToken ct) =>
        await Backups().AsNoTracking().Where(backup => backup.Status == BackupStatus.Ready).ToListAsync(ct);

    public void Add<TEntity>(TEntity entity)
        where TEntity : class => db.Set<TEntity>().Add(entity);

    public void MarkRequested(CompanyBackupSchedule schedule)
    {
        var entry = db.Entry(schedule);
        if (entry.State == EntityState.Unchanged)
        {
            entry.State = EntityState.Modified;
        }
    }

    public void Discard() => db.ChangeTracker.Clear();

    private IQueryable<CompanyBackup> Backups() => db.Set<CompanyBackup>().IgnoreQueryFilters([QueryFilters.Tenant]);

    private IQueryable<CompanyBackupSchedule> Schedules() => db.Set<CompanyBackupSchedule>().IgnoreQueryFilters([QueryFilters.Tenant]);
}

/// <summary>
/// Lo que va en el ZIP del respaldo, leído de las tablas de la empresa sin rastreo. Cada consulta proyecta solo los campos
/// del contrato de <see cref="ICompanyBackupSource"/>: las columnas secretas (el PIN y su cifrado, el id del software y del
/// set de pruebas, la referencia del certificado, la llave técnica, el usuario y la contraseña del correo) nunca se leen.
/// </summary>
internal sealed class EfCompanyBackupSource(ImpiFactDbContext db) : ICompanyBackupSource
{
    /// <summary>Documentos por página: la lista y sus archivos salen en dos consultas por página.</summary>
    internal const int PageSize = 500;

    public async Task<BackupCompany?> GetCompanyAsync(Guid companyId, CancellationToken ct)
    {
        var company = await db.Set<Company>().AsNoTracking().FirstOrDefaultAsync(row => row.Id == companyId, ct);
        if (company is null)
        {
            return null;
        }

        var liabilities = await Of<CompanyLiability>(companyId).Select(row => row.TypeLiabilityId).OrderBy(id => id).ToListAsync(ct);
        var environments = await Of<CompanyEnvironment>(companyId)
            .OrderBy(row => row.DocumentKind)
            .Select(row => new { row.DocumentKind, row.TypeEnvironmentId })
            .ToListAsync(ct);
        var software = await Of<CompanySoftware>(companyId)
            .OrderBy(row => row.DocumentKind).ThenBy(row => row.TypeEnvironmentId)
            .Select(row => new { row.DocumentKind, row.TypeEnvironmentId, row.DianUrl })
            .ToListAsync(ct);
        var certificates = await Of<Certificate>(companyId)
            .OrderBy(row => row.NotBefore)
            .Select(row => new BackupCertificate(row.Name, row.Subject, row.Issuer, row.NotBefore, row.NotAfter, row.IsActive))
            .ToListAsync(ct);
        var mail = await Of<CompanyMailSettings>(companyId)
            .Select(row => new BackupMailServer(row.UsePlatformDefault, row.Host, row.Port, row.Encryption, row.FromAddress, row.FromName))
            .FirstOrDefaultAsync(ct);
        return new BackupCompany
        {
            Id = company.Id,
            Nit = company.IdentificationNumber,
            Dv = company.Dv,
            Name = company.Name,
            Email = company.Email,
            Phone = company.Phone,
            Address = company.Address,
            MerchantRegistration = company.MerchantRegistration,
            TypeDocumentIdentificationId = company.TypeDocumentIdentificationId,
            TypeOrganizationId = company.TypeOrganizationId,
            TypeRegimeId = company.TypeRegimeId,
            MunicipalityId = company.MunicipalityId,
            CountryId = company.CountryId,
            LanguageId = company.LanguageId,
            TaxId = company.TaxId,
            TypeCurrencyId = company.TypeCurrencyId,
            TypeOperationId = company.TypeOperationId,
            IsActive = company.IsActive,
            LiabilityIds = liabilities,
            Environments = [.. environments.Select(row => new BackupEnvironment(Snake(row.DocumentKind), row.TypeEnvironmentId))],
            Software = [.. software.Select(row => new BackupSoftware(Snake(row.DocumentKind), row.TypeEnvironmentId, row.DianUrl))],
            Certificates = certificates,
            MailServer = mail,
        };
    }

    public IAsyncEnumerable<BackupCustomer> CustomersAsync(Guid companyId, CancellationToken ct) =>
        db.Set<Customer>().AsNoTracking().IgnoreQueryFilters([QueryFilters.Tenant, QueryFilters.SoftDelete])
            .Where(row => row.CompanyId == companyId)
            .OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new BackupCustomer
            {
                Id = row.Id,
                TypeDocumentIdentificationId = row.TypeDocumentIdentificationId,
                IdentificationNumber = row.IdentificationNumber,
                Dv = row.Dv,
                Name = row.Name,
                Phone = row.Phone,
                Address = row.Address,
                Email = row.Email,
                MunicipalityId = row.MunicipalityId,
                TypeOrganizationId = row.TypeOrganizationId,
                TypeRegimeId = row.TypeRegimeId,
                TypeLiabilityId = row.TypeLiabilityId,
                MerchantRegistration = row.MerchantRegistration,
                IsActive = row.IsActive,
                DeletedAt = row.DeletedAt,
            })
            .AsAsyncEnumerable();

    public IAsyncEnumerable<BackupProduct> ProductsAsync(Guid companyId, CancellationToken ct) =>
        db.Set<Item>().AsNoTracking().IgnoreQueryFilters([QueryFilters.Tenant, QueryFilters.SoftDelete])
            .Where(row => row.CompanyId == companyId)
            .OrderBy(row => row.Code).ThenBy(row => row.Id)
            .Select(row => new BackupProduct
            {
                Id = row.Id,
                Code = row.Code,
                Name = row.Name,
                Description = row.Description,
                UnitMeasureId = row.UnitMeasureId,
                TypeItemIdentificationId = row.TypeItemIdentificationId,
                SaleUnitPrice = row.SaleUnitPrice,
                TaxId = row.TaxId,
                TaxPercent = row.TaxPercent,
                TaxPerUnitAmount = row.TaxPerUnitAmount,
                IsActive = row.IsActive,
                DeletedAt = row.DeletedAt,
            })
            .AsAsyncEnumerable();

    public IAsyncEnumerable<BackupResolution> ResolutionsAsync(Guid companyId, CancellationToken ct) =>
        Of<Resolution>(companyId)
            .OrderBy(row => row.DocumentTypeId).ThenBy(row => row.TypeEnvironmentId).ThenBy(row => row.CreatedAt).ThenBy(row => row.Id)
            .Select(row => new BackupResolution
            {
                Id = row.Id,
                DocumentTypeId = row.DocumentTypeId,
                TypeEnvironmentId = row.TypeEnvironmentId,
                Prefix = row.Prefix,
                ResolutionNumber = row.ResolutionNumber,
                ResolutionDate = row.ResolutionDate,
                RangeFrom = row.RangeFrom,
                RangeTo = row.RangeTo,
                ValidFrom = row.ValidFrom,
                ValidTo = row.ValidTo,
                IsActive = row.IsActive,
            })
            .AsAsyncEnumerable();

    /// <summary>
    /// Páginas ordenadas por fecha de creación e id, así un documento nuevo que llega durante el respaldo queda al final y no
    /// mueve las páginas anteriores. De los archivos solo la revisión más reciente de cada tipo, sin el ZIP enviado a la DIAN.
    /// </summary>
    public async IAsyncEnumerable<IReadOnlyList<BackupDocument>> DocumentPagesAsync(
        Guid companyId, [EnumeratorCancellation] CancellationToken ct)
    {
        for (var skip = 0; ; skip += PageSize)
        {
            var page = await Of<Document>(companyId)
                .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id)
                .Skip(skip).Take(PageSize)
                .Select(row => new
                {
                    row.Id,
                    row.DocumentTypeId,
                    row.TypeEnvironmentId,
                    row.FullNumber,
                    row.Status,
                    row.Cufe,
                    row.IssueDate,
                    row.IssuedAt,
                    CustomerIdentificationNumber = row.CustomerSnapshot.IdentificationNumber,
                    CustomerName = row.CustomerSnapshot.Name,
                    row.CurrencyId,
                    row.TaxExclusiveAmount,
                    row.TaxInclusiveAmount,
                    row.PayableAmount,
                    row.DianStatusCode,
                    row.DianStatusDescription,
                    row.AcceptedAt,
                })
                .ToListAsync(ct);
            if (page.Count == 0)
            {
                yield break;
            }

            var ids = page.Select(row => row.Id).ToList();
            var files = (await Of<DocumentFile>(companyId)
                    .Where(file => ids.Contains(file.DocumentId) && file.Kind != DocumentFileKind.SentZip)
                    .Select(file => new { file.DocumentId, file.Kind, file.Revision, file.StorageKey })
                    .ToListAsync(ct))
                .GroupBy(file => (file.DocumentId, file.Kind))
                .Select(group => group.MaxBy(file => file.Revision)!)
                .ToLookup(file => file.DocumentId);

            yield return [.. page.Select(row => new BackupDocument
            {
                Id = row.Id,
                DocumentTypeId = row.DocumentTypeId,
                TypeEnvironmentId = row.TypeEnvironmentId,
                FullNumber = row.FullNumber,
                Status = Snake(row.Status),
                Cufe = row.Cufe,
                IssueDate = row.IssueDate,
                IssuedAt = row.IssuedAt,
                CustomerIdentificationNumber = row.CustomerIdentificationNumber,
                CustomerName = row.CustomerName,
                CurrencyId = row.CurrencyId,
                TaxExclusiveAmount = row.TaxExclusiveAmount,
                TaxInclusiveAmount = row.TaxInclusiveAmount,
                PayableAmount = row.PayableAmount,
                DianStatusCode = row.DianStatusCode,
                DianStatusDescription = row.DianStatusDescription,
                AcceptedAt = row.AcceptedAt,
                Files = [.. files[row.Id].OrderBy(file => file.Kind).Select(file => new BackupFile(Snake(file.Kind), file.StorageKey))],
            })];

            if (page.Count < PageSize)
            {
                yield break;
            }
        }
    }

    public IAsyncEnumerable<BackupReceivedDocument> ReceivedDocumentsAsync(Guid companyId, CancellationToken ct) =>
        Of<ReceivedDocument>(companyId)
            .OrderBy(row => row.IssueDate).ThenBy(row => row.Id)
            .Select(row => new BackupReceivedDocument
            {
                Id = row.Id,
                SupplierIdentificationNumber = row.SupplierIdentificationNumber,
                SupplierDv = row.SupplierDv,
                SupplierName = row.SupplierName,
                SupplierEmail = row.SupplierEmail,
                DocumentTypeId = row.DocumentTypeId,
                Prefix = row.Prefix,
                Number = row.Number,
                Cufe = row.Cufe,
                IssueDate = row.IssueDate,
                TypeEnvironmentId = row.TypeEnvironmentId,
                LineExtensionAmount = row.LineExtensionAmount,
                TaxExclusiveAmount = row.TaxExclusiveAmount,
                AllowanceTotalAmount = row.AllowanceTotalAmount,
                TaxAmount = row.TaxAmount,
                PayableAmount = row.PayableAmount,
            })
            .AsAsyncEnumerable();

    public async IAsyncEnumerable<BackupRadianEvent> RadianEventsAsync(Guid companyId, [EnumeratorCancellation] CancellationToken ct)
    {
        var rows = Of<DocumentEvent>(companyId)
            .OrderBy(row => row.IssuedAt).ThenBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.DocumentId,
                row.ReceivedDocumentId,
                row.EventId,
                row.Cude,
                row.Number,
                row.IssuedAt,
                row.Status,
                row.DianStatusCode,
                row.DianStatusDescription,
            })
            .AsAsyncEnumerable();
        await foreach (var row in rows.WithCancellation(ct))
        {
            yield return new BackupRadianEvent
            {
                Id = row.Id,
                DocumentId = row.DocumentId,
                ReceivedDocumentId = row.ReceivedDocumentId,
                EventId = row.EventId,
                Cude = row.Cude,
                Number = row.Number,
                IssuedAt = row.IssuedAt,
                Status = Snake(row.Status),
                DianStatusCode = row.DianStatusCode,
                DianStatusDescription = row.DianStatusDescription,
            };
        }
    }

    private IQueryable<TEntity> Of<TEntity>(Guid companyId)
        where TEntity : class, ITenantOwned =>
        db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters([QueryFilters.Tenant]).Where(row => row.CompanyId == companyId);

    /// <summary>Nombre de un valor de enumeración en snake_case (por ejemplo <c>AcceptedWithWarnings</c> → <c>accepted_with_warnings</c>).</summary>
    private static string Snake<TEnum>(TEnum value)
        where TEnum : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
}
