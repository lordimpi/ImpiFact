using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Storage;
using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Features.Companies.Backups;

/// <summary>
/// Arma el ZIP del respaldo de una empresa (fase 7b, T7, S6.1) mientras lee sus datos y sus archivos: escribe cada
/// entrada directo en el flujo de salida, sin cargar el archivo completo en memoria.
/// </summary>
/// <remarks>
/// <para>Contenido del ZIP:</para>
/// <list type="bullet">
/// <item><c>data/company.json</c>: la empresa con su configuración sin secretos.</item>
/// <item><c>data/customers.json</c>, <c>data/products.json</c>, <c>data/resolutions.json</c>,
/// <c>data/received_documents.json</c> y <c>data/radian_events.json</c>: listas JSON.</item>
/// <item><c>data/documents.json</c>: los documentos emitidos, cada uno con su carpeta (<c>folder</c>) y los nombres de
/// sus archivos (<c>files</c>).</item>
/// <item><c>documents/{número}_{id}/</c>: la revisión más reciente de cada archivo del documento (<see cref="FileNames"/>).</item>
/// <item><c>manifest.json</c>, al final: versión del formato, fecha, empresa, conteos y los archivos que no se encontraron
/// en el almacenamiento (<c>missing_files</c>).</item>
/// </list>
/// <para>
/// Los datos llegan del puerto <see cref="ICompanyBackupSource"/>, cuyos registros no tienen campos secretos. Un archivo de
/// documento que ya no está en el almacenamiento no detiene el respaldo: queda en <c>missing_files</c>.
/// </para>
/// </remarks>
internal sealed class CompanyBackupWriter(ICompanyBackupSource source, IBlobStorage storage)
{
    public const int FormatVersion = 1;

    /// <summary>Nombre de cada tipo de archivo dentro de la carpeta del documento. Los demás tipos no van en el respaldo.</summary>
    public static readonly IReadOnlyDictionary<string, string> FileNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["signed_xml"] = "signed.xml",
        ["attached_document"] = "attached-document.xml",
        ["pdf"] = "document.pdf",
        ["dian_response"] = "dian-response.xml",
        ["application_response"] = "application-response.xml",
        ["request_json"] = "request.json",
    };

    /// <summary>JSON en snake_case, con sangría y con las tildes sin escapar (el archivo lo lee una persona).</summary>
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private const int FlushEvery = 200;

    /// <summary>Escribe el ZIP completo en <paramref name="output"/>, que queda abierto.</summary>
    /// <returns>El manifiesto que quedó en el ZIP.</returns>
    /// <exception cref="InvalidOperationException">Si la empresa no existe.</exception>
    public async Task<BackupManifest> WriteAsync(Guid companyId, CompanyBackup backup, DateTimeOffset generatedAt, Stream output, CancellationToken ct)
    {
        var company = await source.GetCompanyAsync(companyId, ct)
            ?? throw new InvalidOperationException($"Company {companyId} does not exist.");
        var missing = new List<string>();
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);

        await WriteJsonAsync(zip, "data/company.json", company, ct);
        var customers = await WriteArrayAsync(zip, "data/customers.json", source.CustomersAsync(companyId, ct), item => item, ct);
        var products = await WriteArrayAsync(zip, "data/products.json", source.ProductsAsync(companyId, ct), item => item, ct);
        var resolutions = await WriteArrayAsync(zip, "data/resolutions.json", source.ResolutionsAsync(companyId, ct), item => item, ct);
        var documents = await WriteArrayAsync(zip, "data/documents.json", Flatten(source.DocumentPagesAsync(companyId, ct)), DocumentEntry, ct);
        var received = await WriteArrayAsync(
            zip, "data/received_documents.json", source.ReceivedDocumentsAsync(companyId, ct), item => item, ct);
        var events = await WriteArrayAsync(zip, "data/radian_events.json", source.RadianEventsAsync(companyId, ct), item => item, ct);

        // Segunda pasada por los documentos: una entrada del ZIP a la vez, así que los archivos van después de la lista.
        var files = 0;
        await foreach (var document in Flatten(source.DocumentPagesAsync(companyId, ct)).WithCancellation(ct))
        {
            foreach (var file in KnownFiles(document))
            {
                var path = $"{FolderOf(document)}/{FileNames[file.Kind]}";
                if (await CopyFileAsync(zip, path, file.StorageKey, ct))
                {
                    files++;
                }
                else
                {
                    missing.Add(path);
                }
            }
        }

        var manifest = new BackupManifest
        {
            FormatVersion = FormatVersion,
            BackupId = backup.Id,
            Kind = BackupRules.KindName(backup.Kind),
            GeneratedAt = generatedAt,
            Company = new BackupManifestCompany(company.Id, company.Nit, company.Dv, company.Name),
            Counts = new BackupCounts(customers, products, resolutions, documents, files, received, events),
            MissingFiles = missing,
        };
        await WriteJsonAsync(zip, "manifest.json", manifest, ct);
        return manifest;
    }

    /// <summary>Carpeta del documento en el ZIP: su número (solo letras, dígitos y guiones) y su id, que la hace única.</summary>
    public static string FolderOf(BackupDocument document)
    {
        var number = new StringBuilder(document.FullNumber.Length);
        foreach (var character in document.FullNumber)
        {
            number.Append(char.IsAsciiLetterOrDigit(character) || character == '-' ? character : '_');
        }

        return $"documents/{number}_{document.Id:N}";
    }

    private static IEnumerable<BackupFile> KnownFiles(BackupDocument document) =>
        document.Files.Where(file => FileNames.ContainsKey(file.Kind)).DistinctBy(file => file.Kind, StringComparer.Ordinal);

    /// <summary>El documento en <c>documents.json</c>: sus campos más su carpeta y los nombres de sus archivos.</summary>
    private static JsonNode DocumentEntry(BackupDocument document)
    {
        var node = JsonSerializer.SerializeToNode(document, Json)!.AsObject();
        node["folder"] = FolderOf(document);
        node["files"] = new JsonArray([.. KnownFiles(document).Select(file => (JsonNode?)JsonValue.Create(FileNames[file.Kind]))]);
        return node;
    }

    private static async IAsyncEnumerable<BackupDocument> Flatten(IAsyncEnumerable<IReadOnlyList<BackupDocument>> pages)
    {
        await foreach (var page in pages)
        {
            foreach (var document in page)
            {
                yield return document;
            }
        }
    }

    private static async Task WriteJsonAsync<T>(ZipArchive zip, string path, T value, CancellationToken ct)
    {
        await using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        await JsonSerializer.SerializeAsync(stream, value, Json, ct);
    }

    /// <summary>Escribe una lista JSON elemento por elemento, vaciando el búfer cada tanto.</summary>
    /// <returns>Cuántos elementos escribió.</returns>
    private static async Task<int> WriteArrayAsync<T, TOut>(
        ZipArchive zip, string path, IAsyncEnumerable<T> items, Func<T, TOut> shape, CancellationToken ct)
    {
        await using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        await using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = Json.Encoder });
        writer.WriteStartArray();
        var count = 0;
        await foreach (var item in items.WithCancellation(ct))
        {
            JsonSerializer.Serialize(writer, shape(item), Json);
            if (++count % FlushEvery == 0)
            {
                await writer.FlushAsync(ct);
            }
        }

        writer.WriteEndArray();
        await writer.FlushAsync(ct);
        return count;
    }

    /// <summary>Copia un archivo del almacenamiento a una entrada nueva del ZIP.</summary>
    /// <returns>Falso si el archivo ya no está en el almacenamiento; entonces no crea la entrada.</returns>
    private async Task<bool> CopyFileAsync(ZipArchive zip, string path, string key, CancellationToken ct)
    {
        Stream content;
        try
        {
            content = await storage.OpenReadAsync(key, ct);
        }
        catch (BlobNotFoundException)
        {
            return false;
        }

        await using (content)
        {
            await using var entry = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
            await content.CopyToAsync(entry, ct);
        }

        return true;
    }
}

/// <summary>El <c>manifest.json</c> del respaldo.</summary>
public sealed record BackupManifest
{
    public int FormatVersion { get; init; }

    public Guid BackupId { get; init; }

    /// <summary><c>manual</c> o <c>scheduled</c>.</summary>
    public string Kind { get; init; } = "";

    public DateTimeOffset GeneratedAt { get; init; }

    public BackupManifestCompany Company { get; init; } = new(Guid.Empty, "", "", "");

    public BackupCounts Counts { get; init; } = new(0, 0, 0, 0, 0, 0, 0);

    /// <summary>Rutas del ZIP de los archivos que no estaban en el almacenamiento.</summary>
    public IReadOnlyList<string> MissingFiles { get; init; } = [];
}

public sealed record BackupManifestCompany(Guid Id, string Nit, string Dv, string Name);

public sealed record BackupCounts(
    int Customers, int Products, int Resolutions, int Documents, int DocumentFiles, int ReceivedDocuments, int RadianEvents);
