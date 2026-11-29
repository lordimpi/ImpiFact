using System.Text.Json.Serialization;

namespace ImpiFact.Application.Abstractions.Companies;

/// <summary>
/// Lo que va en el ZIP del respaldo de una empresa (fase 7b, T7, S6.1): sus datos y los archivos de sus documentos. Lee
/// todas las tablas de la empresa sin el filtro de tenant (el Worker no tiene empresa en el contexto), siempre con la
/// empresa en el WHERE, y entrega las filas por partes para no cargarlas todas en memoria.
/// </summary>
/// <remarks>
/// Los registros de este archivo son el contrato de los datos del respaldo: solo llevan campos que no son secretos. Nunca
/// el PIN ni su cifrado, el id del software ni el del set de pruebas, el certificado ni su contraseña, la llave técnica de
/// la resolución, el usuario ni la contraseña del correo, llaves de API, hashes ni tokens. Una prueba de Application
/// revisa los nombres de los campos del ZIP y una de integración busca los valores secretos en cada archivo.
/// </remarks>
public interface ICompanyBackupSource
{
    /// <summary>La empresa con su configuración sin secretos; nula si no existe.</summary>
    Task<BackupCompany?> GetCompanyAsync(Guid companyId, CancellationToken ct);

    IAsyncEnumerable<BackupCustomer> CustomersAsync(Guid companyId, CancellationToken ct);

    IAsyncEnumerable<BackupProduct> ProductsAsync(Guid companyId, CancellationToken ct);

    IAsyncEnumerable<BackupResolution> ResolutionsAsync(Guid companyId, CancellationToken ct);

    /// <summary>
    /// Los documentos emitidos en páginas ordenadas por id, cada uno con la revisión más reciente de sus archivos. Se puede
    /// recorrer más de una vez: el ZIP primero escribe la lista y después los archivos.
    /// </summary>
    IAsyncEnumerable<IReadOnlyList<BackupDocument>> DocumentPagesAsync(Guid companyId, CancellationToken ct);

    IAsyncEnumerable<BackupReceivedDocument> ReceivedDocumentsAsync(Guid companyId, CancellationToken ct);

    IAsyncEnumerable<BackupRadianEvent> RadianEventsAsync(Guid companyId, CancellationToken ct);
}

/// <summary>La empresa en el respaldo (<c>data/company.json</c>).</summary>
public sealed record BackupCompany
{
    public Guid Id { get; init; }

    public string Nit { get; init; } = "";

    public string Dv { get; init; } = "";

    public string Name { get; init; } = "";

    public string Email { get; init; } = "";

    public string Phone { get; init; } = "";

    public string Address { get; init; } = "";

    public string? MerchantRegistration { get; init; }

    public int TypeDocumentIdentificationId { get; init; }

    public int TypeOrganizationId { get; init; }

    public int TypeRegimeId { get; init; }

    public int MunicipalityId { get; init; }

    public int CountryId { get; init; }

    public int LanguageId { get; init; }

    public int TaxId { get; init; }

    public int TypeCurrencyId { get; init; }

    public int TypeOperationId { get; init; }

    public bool IsActive { get; init; }

    public IReadOnlyList<int> LiabilityIds { get; init; } = [];

    /// <summary>Ambiente de cada familia de documentos.</summary>
    public IReadOnlyList<BackupEnvironment> Environments { get; init; } = [];

    /// <summary>Qué software hay configurado, por familia y ambiente; sin su id ni su PIN.</summary>
    public IReadOnlyList<BackupSoftware> Software { get; init; } = [];

    /// <summary>Datos públicos de los certificados; nunca el archivo ni su contraseña.</summary>
    public IReadOnlyList<BackupCertificate> Certificates { get; init; } = [];

    /// <summary>El servidor de correo propio, sin usuario ni contraseña; nulo si no tiene.</summary>
    public BackupMailServer? MailServer { get; init; }
}

public sealed record BackupEnvironment(string DocumentKind, int TypeEnvironmentId);

public sealed record BackupSoftware(string DocumentKind, int TypeEnvironmentId, string DianUrl);

public sealed record BackupCertificate(string Name, string Subject, string Issuer, DateTimeOffset NotBefore, DateTimeOffset NotAfter, bool IsActive);

public sealed record BackupMailServer(bool UsePlatformDefault, string? Host, int? Port, string? Encryption, string? FromAddress, string? FromName);

/// <summary>Un cliente (<c>data/customers.json</c>), también los desactivados.</summary>
public sealed record BackupCustomer
{
    public Guid Id { get; init; }

    public int TypeDocumentIdentificationId { get; init; }

    public string IdentificationNumber { get; init; } = "";

    public string? Dv { get; init; }

    public string Name { get; init; } = "";

    public string? Phone { get; init; }

    public string? Address { get; init; }

    public string? Email { get; init; }

    public int? MunicipalityId { get; init; }

    public int? TypeOrganizationId { get; init; }

    public int? TypeRegimeId { get; init; }

    public int? TypeLiabilityId { get; init; }

    public string? MerchantRegistration { get; init; }

    public bool IsActive { get; init; }

    public DateTimeOffset? DeletedAt { get; init; }
}

/// <summary>Un producto (<c>data/products.json</c>), también los desactivados.</summary>
public sealed record BackupProduct
{
    public Guid Id { get; init; }

    public string Code { get; init; } = "";

    public string Name { get; init; } = "";

    public string? Description { get; init; }

    public int UnitMeasureId { get; init; }

    public int TypeItemIdentificationId { get; init; }

    public decimal SaleUnitPrice { get; init; }

    public int? TaxId { get; init; }

    public decimal? TaxPercent { get; init; }

    public decimal? TaxPerUnitAmount { get; init; }

    public bool IsActive { get; init; }

    public DateTimeOffset? DeletedAt { get; init; }
}

/// <summary>Una resolución de numeración (<c>data/resolutions.json</c>), sin su llave técnica.</summary>
public sealed record BackupResolution
{
    public Guid Id { get; init; }

    public int DocumentTypeId { get; init; }

    public int TypeEnvironmentId { get; init; }

    public string? Prefix { get; init; }

    public string? ResolutionNumber { get; init; }

    public DateOnly? ResolutionDate { get; init; }

    public long RangeFrom { get; init; }

    public long RangeTo { get; init; }

    public DateOnly? ValidFrom { get; init; }

    public DateOnly? ValidTo { get; init; }

    public bool IsActive { get; init; }
}

/// <summary>Un documento emitido (<c>data/documents.json</c>) con los archivos que van en su carpeta.</summary>
public sealed record BackupDocument
{
    public Guid Id { get; init; }

    public int DocumentTypeId { get; init; }

    public int TypeEnvironmentId { get; init; }

    public string FullNumber { get; init; } = "";

    /// <summary>Estado en inglés y snake_case (por ejemplo <c>accepted</c>).</summary>
    public string Status { get; init; } = "";

    public string? Cufe { get; init; }

    public DateOnly IssueDate { get; init; }

    public DateTimeOffset IssuedAt { get; init; }

    public string CustomerIdentificationNumber { get; init; } = "";

    public string CustomerName { get; init; } = "";

    public int CurrencyId { get; init; }

    public decimal TaxExclusiveAmount { get; init; }

    public decimal TaxInclusiveAmount { get; init; }

    public decimal PayableAmount { get; init; }

    public string? DianStatusCode { get; init; }

    public string? DianStatusDescription { get; init; }

    public DateTimeOffset? AcceptedAt { get; init; }

    /// <summary>La revisión más reciente de cada archivo; no va en el JSON (el JSON lista los nombres en el ZIP).</summary>
    [JsonIgnore]
    public IReadOnlyList<BackupFile> Files { get; init; } = [];
}

/// <summary>Un archivo de un documento en el almacenamiento de archivos.</summary>
/// <param name="Kind">Tipo en snake_case: <c>signed_xml</c>, <c>attached_document</c>, <c>pdf</c>, <c>dian_response</c>, <c>request_json</c> o <c>application_response</c>.</param>
/// <param name="StorageKey">Clave del archivo; nunca se escribe en el ZIP.</param>
public sealed record BackupFile(string Kind, string StorageKey);

/// <summary>Un documento recibido de un proveedor (<c>data/received_documents.json</c>).</summary>
public sealed record BackupReceivedDocument
{
    public Guid Id { get; init; }

    public string SupplierIdentificationNumber { get; init; } = "";

    public string SupplierDv { get; init; } = "";

    public string SupplierName { get; init; } = "";

    public string? SupplierEmail { get; init; }

    public int DocumentTypeId { get; init; }

    public string Prefix { get; init; } = "";

    public string Number { get; init; } = "";

    public string Cufe { get; init; } = "";

    public DateOnly IssueDate { get; init; }

    public int TypeEnvironmentId { get; init; }

    public decimal LineExtensionAmount { get; init; }

    public decimal TaxExclusiveAmount { get; init; }

    public decimal AllowanceTotalAmount { get; init; }

    public decimal TaxAmount { get; init; }

    public decimal PayableAmount { get; init; }
}

/// <summary>Un evento RADIAN (<c>data/radian_events.json</c>) de un documento emitido o recibido.</summary>
public sealed record BackupRadianEvent
{
    public Guid Id { get; init; }

    public Guid? DocumentId { get; init; }

    public Guid? ReceivedDocumentId { get; init; }

    /// <summary>Código del evento en el catálogo (por ejemplo, el acuse de recibo 030).</summary>
    public int EventId { get; init; }

    public string Cude { get; init; } = "";

    public string? Number { get; init; }

    public DateTimeOffset IssuedAt { get; init; }

    public string Status { get; init; } = "";

    public string? DianStatusCode { get; init; }

    public string? DianStatusDescription { get; init; }
}
