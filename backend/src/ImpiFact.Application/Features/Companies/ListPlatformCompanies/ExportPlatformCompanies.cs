using System.Globalization;
using System.Text;
using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Documents;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Results;

namespace ImpiFact.Application.Features.Companies.ListPlatformCompanies;

/// <summary>
/// <c>GET /api/v1/platform/companies/export.csv</c> y <c>/export.xlsx</c>: las empresas del listado con la misma búsqueda,
/// el mismo filtro por alerta y el mismo orden, sin cursor, en un CSV o en un libro de Excel. Operación de plataforma.
/// </summary>
/// <param name="Search">Texto que contiene el NIT o la razón social, sin distinguir mayúsculas.</param>
/// <param name="Alert">Solo las empresas con esta alerta (uno de los nombres de <see cref="PlatformCompanyAlerts.Names"/>).</param>
public sealed record ExportPlatformCompaniesQuery(string? Search, string? Alert) : ICompanyOptional
{
    /// <summary>Máximo de filas de una exportación, el mismo de la exportación de documentos.</summary>
    public const int MaxRows = 50_000;
}

/// <summary>
/// Exportación lista para escribir. Las filas ya están leídas: el listado de empresas es corto comparado con el de
/// documentos, así que no hace falta leerlas por partes.
/// </summary>
public sealed class PlatformCompanyExport(IReadOnlyList<PlatformCompanyRow> rows, ISpreadsheetWriter spreadsheets)
{
    /// <summary>Tipo de contenido del libro de Excel (.xlsx).</summary>
    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Nombre de la única hoja del libro.</summary>
    public const string SheetName = "Empresas";

    public string CsvFileName => "empresas.csv";

    public string XlsxFileName => "empresas.xlsx";

    /// <summary>Escribe el CSV en <paramref name="output"/> (por ejemplo, el cuerpo de la respuesta HTTP).</summary>
    public Task WriteCsvAsync(Stream output, CancellationToken ct) => PlatformCompanyCsv.WriteAsync(output, rows, ct);

    /// <summary>Escribe el libro de Excel en <paramref name="output"/>, con las columnas del CSV como texto.</summary>
    public Task WriteXlsxAsync(Stream output, CancellationToken ct) =>
        spreadsheets.WriteAsync(output, SheetName, PlatformCompanyCsv.Columns, rows.Select(PlatformCompanyCsv.Values).ToAsyncEnumerable(), ct);
}

/// <summary>
/// Columnas y formato del CSV de empresas, el mismo de la exportación de documentos para abrirlo con doble clic en una
/// hoja de cálculo en español de Colombia: UTF-8 con BOM, separador <c>;</c>, fin de línea CRLF y encabezados en
/// español. Un texto que empieza por <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c> o un tabulador lleva antes un apóstrofo, para
/// que la hoja no lo ejecute como fórmula.
/// </summary>
internal static class PlatformCompanyCsv
{
    public const char Separator = ';';

    /// <summary>Columnas en orden; en el Excel todas son texto.</summary>
    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("Razón social", SpreadsheetCellKind.Text, 40),
        new("NIT", SpreadsheetCellKind.Text, 14),
        new("Correo", SpreadsheetCellKind.Text, 32),
        new("Plan", SpreadsheetCellKind.Text, 20),
        new("Estado", SpreadsheetCellKind.Text, 10),
        new("Alertas", SpreadsheetCellKind.Text, 60),
    ];

    /// <summary>Los valores de una fila, en el orden de <see cref="Columns"/>.</summary>
    public static object?[] Values(PlatformCompanyRow row) =>
    [
        row.Name,
        $"{row.Nit}-{row.Dv}",
        row.Email,
        row.PlanName,
        row.IsActive ? "Activa" : "Inactiva",
        string.Join(", ", row.Alerts.Order().Select(alert => PlatformCompanyAlerts.Labels[alert])),
    ];

    public static async Task WriteAsync(Stream output, IEnumerable<PlatformCompanyRow> rows, CancellationToken ct)
    {
        // Sin Dispose síncrono: el cuerpo de la respuesta HTTP no acepta escrituras síncronas.
        await using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), bufferSize: 16 * 1024, leaveOpen: true)
        {
            NewLine = "\r\n",
        };
        await writer.WriteLineAsync(string.Join(Separator, Columns.Select(column => Cell(column.Header))));
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(string.Join(Separator, Values(row).Select(value => Cell((string?)value ?? ""))));
        }

        await writer.FlushAsync(ct);
    }

    /// <summary>Texto de una celda: neutraliza fórmulas y va entre comillas si trae separador, comillas o saltos de línea.</summary>
    private static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}

internal sealed class ExportPlatformCompaniesValidator : AbstractValidator<ExportPlatformCompaniesQuery>
{
    public ExportPlatformCompaniesValidator()
    {
        RuleFor(query => query.Search).ValidSearch();
        RuleFor(query => query.Alert).ValidAlert();
    }
}

/// <summary>
/// Pide una fila más que el máximo: si llega, responde 422 antes de escribir nada, así el cliente recibe un error claro y
/// no un archivo cortado.
/// </summary>
internal sealed class ExportPlatformCompaniesHandler(
    IPlatformCompanyReads companies, ITenantContext tenant, IClock clock, ISpreadsheetWriter spreadsheets)
    : IHandler<ExportPlatformCompaniesQuery, PlatformCompanyExport>
{
    private const int MaxRows = ExportPlatformCompaniesQuery.MaxRows;

    /// <summary>Miles con punto, como en Colombia, sin depender de los datos regionales del sistema.</summary>
    private static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = "." };

    public async Task<Result<PlatformCompanyExport>> HandleAsync(ExportPlatformCompaniesQuery request, CancellationToken ct)
    {
        if (!PlatformCompanyAlerts.IsPlatform(tenant))
        {
            return PlatformCompanyAlerts.PlatformOnly;
        }

        var filter = new PlatformCompanyFilter(
            PlatformCompanyAlerts.Search(request.Search), After: null, MaxRows + 1, PlatformCompanyAlerts.Dates(clock.UtcNow),
            PlatformCompanyAlerts.Parse(request.Alert));
        var rows = await companies.ListAsync(filter, ct);
        if (rows.Count > MaxRows)
        {
            return new Error(
                "company.export_too_large",
                string.Create(Numbers, $"La exportación tiene más de {MaxRows:N0} empresas, el máximo. Acote la búsqueda o filtre por una alerta."),
                ErrorType.Validation);
        }

        return new PlatformCompanyExport(rows, spreadsheets);
    }
}
