using System.Globalization;
using System.IO.Compression;
using System.Text;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Email;
using ImpiFact.Dian.Attached;

namespace ImpiFact.Application.Features.Documents.Email;

/// <summary>Datos del documento y de la empresa emisora que muestra el correo.</summary>
/// <param name="CompanyName">Razón social de la empresa emisora.</param>
/// <param name="CustomerName">Nombre del comprador, de la copia del cliente en el documento.</param>
/// <param name="DocumentTypeCode">DIAN code of the document type (<c>type_documents.code</c>: 01, 91, 05…); it names the document in the email.</param>
/// <param name="IssueDate">Fecha de emisión en hora de Colombia.</param>
/// <param name="Total">Valor a pagar del documento.</param>
/// <param name="DianQueryUrl">Dirección de consulta del documento en la DIAN, con su CUFE o CUDE al final.</param>
/// <param name="CompanyAddress">Company address for the footer; blank leaves it out.</param>
/// <param name="CompanyMunicipality">Name of the company municipality for the footer; null or blank leaves it out.</param>
/// <param name="CompanyPhone">Company phone for the footer; blank leaves it out.</param>
/// <param name="CompanyEmail">Company email for the footer; blank leaves it out.</param>
/// <param name="Logo">Company logo shown at the top; null shows only the company name.</param>
internal sealed record DocumentEmailContent(
    string CompanyName,
    string CustomerName,
    string DocumentTypeCode,
    string FullNumber,
    DateOnly IssueDate,
    decimal Total,
    string DianQueryUrl,
    string? CompanyAddress,
    string? CompanyMunicipality,
    string? CompanyPhone,
    string? CompanyEmail,
    CompanyLogoImage? Logo);

/// <summary>
/// Asunto, adjunto y cuerpo del correo de un documento aceptado. El asunto y el ZIP siguen el formato que exige la DIAN
/// (<c>InvoiceMail</c> y <c>DocumentTrait::zipEmail</c>); the body is ImpiFact's own design, branded with the issuer: its
/// logo on top, a sober card with the document data, the «Verificar en la DIAN» button and a footer with the company
/// contact, in line with the PDF.
/// </summary>
/// <remarks>
/// El ZIP no lleva anexos (<c>anx-*</c>), porque la emisión no los guarda todavía. La fecha es la de emisión del
/// documento. The HTML is email-client safe: table layout, inline styles only, at most 600px wide, and the logo as an
/// inline image referenced by Content-ID (<see cref="InlineLogo"/>), never a <c>data:</c> URI (Gmail blocks them) nor a
/// remote URL.
/// </remarks>
internal static class DocumentEmailComposer
{
    /// <summary>Content-ID of the inline company logo; the HTML shows it with <c>src="cid:…"</c>.</summary>
    public const string LogoContentId = "company-logo@impifact";

    private const string FontFamily = "Arial, Helvetica, sans-serif";
    private const string TextColor = "#111827";
    private const string MutedColor = "#6b7280";
    private const string BorderColor = "#e5e7eb";
    private const string PageColor = "#f3f4f6";
    private const string CardColor = "#f9fafb";
    private const string ButtonColor = "#1f2937";
    private const string Separator = " · ";

    /// <summary>Colombian peso amounts: dot for thousands and comma for decimals, as <c>$ 10.000,00</c>.</summary>
    private static readonly NumberFormatInfo PesoFormat = new()
    {
        NumberGroupSeparator = ".", NumberDecimalSeparator = ",", NumberDecimalDigits = 2, NegativeSign = "-",
    };

    /// <summary>Prefixes of the support-document family's XML names (<c>DianFileNames.Prefix</c>).</summary>
    private static readonly string[] SupportDocumentPrefixes = ["dse", "nds"];

    /// <summary>Prefixes of the XML names whose entry gives the attached-document name.</summary>
    private static readonly string[] EntryPrefixes = ["fv", "nc", "nd", "dse"];

    /// <summary>
    /// Asunto con el formato que exige la DIAN para el correo del documento electrónico y que arma el PHP:
    /// <c>NIT;nombre;prefijonúmero;código del tipo de documento;nombre</c>.
    /// </summary>
    public static string Subject(string companyNit, string companyName, string fullNumber, string documentTypeCode) =>
        $"{companyNit};{companyName};{fullNumber};{documentTypeCode};{companyName}";

    /// <summary>
    /// Nombre (sin extensión) del adjunto: el del XML que se envió a la DIAN dentro del ZIP con su prefijo
    /// <c>fv</c>, <c>nc</c> o <c>nd</c> cambiado por <c>ad</c> (el PHP toma el XmlFileName que devuelve la DIAN, que es
    /// ese mismo nombre), con <c>atacheddocument_name_prefix</c> delante si la solicitud lo trae.
    /// </summary>
    /// <param name="sentZip">Último ZIP enviado a la DIAN; si falta, el nombre sale del número del documento.</param>
    /// <remarks>
    /// The support document (<c>dse</c>) and its adjustment note (<c>nds</c>) get <c>ad</c> in place of their three-letter
    /// prefix: the PHP replaces <c>dse</c> and then <c>nd</c> and <c>ads</c> by <c>ad</c> (SupportDocumentController 364,
    /// SdCreditNoteController 330), which leaves the same name.
    /// </remarks>
    public static string AttachedDocumentName(string? prefix, byte[]? sentZip, string fullNumber)
    {
        var name = EntryName(sentZip) switch
        {
            { } entry when SupportDocumentPrefixes.Any(tag => entry.StartsWith(tag, StringComparison.Ordinal)) => string.Concat("ad", entry.AsSpan(3)),
            { } entry => AttachedDocumentFileName.FromDianXmlFileName(entry),
            null => "ad-" + fullNumber,
        };
        return (prefix ?? string.Empty) + name;
    }

    /// <summary>
    /// El ZIP <c>{nombre}.zip</c> con el AttachedDocument como <c>{nombre}.xml</c> y el PDF como <c>{nombre}.pdf</c>,
    /// como <c>zipEmail</c> del PHP.
    /// </summary>
    public static EmailAttachment Attachment(string name, byte[] attachedDocumentXml, byte[] pdf)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, name + ".xml", attachedDocumentXml);
            Add(archive, name + ".pdf", pdf);
        }

        return new EmailAttachment(name + ".zip", "application/zip", buffer.ToArray());
    }

    /// <summary>
    /// The company logo as an inline attachment with <see cref="LogoContentId"/>, the image <see cref="Body"/> shows on
    /// top; null when the company has no logo.
    /// </summary>
    public static EmailAttachment? InlineLogo(CompanyLogoImage? logo) => logo is null
        ? null
        : new EmailAttachment(logo.ContentType == CompanyLogoFormat.Jpeg ? "logo.jpg" : "logo.png", logo.ContentType, logo.Content, LogoContentId);

    /// <summary>
    /// Cuerpo del correo en HTML y en texto, con la marca del emisor: logo (o solo la razón social si no tiene), saludo,
    /// tarjeta con el tipo y número del documento, la fecha y el total, el botón «Verificar en la DIAN» y un pie con la
    /// dirección, el municipio, el teléfono y el correo de la empresa. Si la solicitud trae su propio HTML, esa parte va
    /// tal cual: <c>html_header</c> en lugar del saludo, <c>html_body</c> en lugar de la tarjeta, <c>html_buttons</c>
    /// antes del botón de la DIAN (que siempre va) y <c>html_footer</c> en lugar del contacto de la empresa. Los datos
    /// del documento y de la empresa siempre se escapan.
    /// </summary>
    public static (string Html, string Text) Body(DocumentEmailContent content, DocumentEmailRequest request)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(request);
        var (label, sentence) = KindOf(content.DocumentTypeCode);
        var date = content.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var total = "$ " + content.Total.ToString("N2", PesoFormat);
        var greeting = $"Hola, {content.CustomerName}";
        var notice = $"Le enviamos {sentence}.";
        const string attachedNotice = "Adjunto: PDF y XML (ZIP)";
        const string signature = "Enviado con ImpiFact";
        var contact = ContactLines(content);
        string[] rows = [label, content.FullNumber, "Fecha", date, "Total", total];

        var html = new StringBuilder()
            .Append("<!doctype html>\n<html lang=\"es\">\n<head>\n<meta charset=\"UTF-8\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">\n")
            .Append("<title>").Append(Encode($"{label} {content.FullNumber} de {content.CompanyName}")).Append("</title>\n</head>\n")
            .Append($"<body style=\"margin: 0; padding: 0; background-color: {PageColor};\">\n")
            .Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"background-color: {PageColor};\">\n")
            .Append("<tr>\n<td align=\"center\" style=\"padding: 24px 12px;\">\n")
            .Append("<table role=\"presentation\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width: 100%; max-width: 600px; ")
            .Append($"background-color: #ffffff; border: 1px solid {BorderColor}; border-radius: 8px; font-family: {FontFamily}; color: {TextColor};\">\n");

        // Header: the issuer logo (inline, by Content-ID) and its name.
        html.Append($"<tr>\n<td align=\"center\" style=\"padding: 28px 32px 20px; border-bottom: 1px solid {BorderColor};\">\n")
            .Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" align=\"center\">\n");
        if (content.Logo is not null)
        {
            html.Append("<tr>\n<td align=\"center\" style=\"padding-bottom: 12px;\">")
                .Append($"<img src=\"cid:{LogoContentId}\" alt=\"{Encode(content.CompanyName)}\" height=\"56\" ")
                .Append("style=\"display: block; height: 56px; width: auto; max-width: 220px; border: 0; outline: none; text-decoration: none;\">")
                .Append("</td>\n</tr>\n");
        }

        html.Append($"<tr>\n<td align=\"center\" style=\"font-family: {FontFamily}; font-size: 16px; font-weight: bold; letter-spacing: 0.3px; color: {TextColor};\">")
            .Append(Encode(content.CompanyName)).Append("</td>\n</tr>\n</table>\n</td>\n</tr>\n");

        // Greeting.
        html.Append($"<tr>\n<td style=\"padding: 28px 32px 0; font-family: {FontFamily}; font-size: 15px; line-height: 22px; color: {TextColor};\">\n")
            .Append(request.HtmlHeader ?? string.Concat(
                $"<p style=\"margin: 0 0 4px;\">{Encode(greeting)}</p>\n",
                $"<p style=\"margin: 0;\">{Encode(notice)}</p>\n"))
            .Append("</td>\n</tr>\n");

        // Document card.
        html.Append($"<tr>\n<td style=\"padding: 20px 32px 0; font-family: {FontFamily}; color: {TextColor};\">\n");
        if (request.HtmlBody is not null)
        {
            html.Append(request.HtmlBody);
        }
        else
        {
            html.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" ")
                .Append($"style=\"border: 1px solid {BorderColor}; border-radius: 6px; background-color: {CardColor};\">\n");
            for (var row = 0; row < rows.Length; row += 2)
            {
                var divider = row + 2 < rows.Length ? $" border-bottom: 1px solid {BorderColor};" : string.Empty;
                html.Append("<tr>\n")
                    .Append($"<td style=\"padding: 12px 16px; font-family: {FontFamily}; font-size: 13px; color: {MutedColor};{divider}\">")
                    .Append(Encode(rows[row])).Append("</td>\n")
                    .Append($"<td align=\"right\" style=\"padding: 12px 16px; font-family: {FontFamily}; font-size: 14px; font-weight: bold; color: {TextColor};{divider}\">")
                    .Append(Encode(rows[row + 1])).Append("</td>\n</tr>\n");
            }

            html.Append("</table>\n")
                .Append($"<p style=\"margin: 12px 0 0; font-size: 13px; color: {MutedColor};\">{attachedNotice}</p>\n");
        }

        html.Append("</td>\n</tr>\n");

        // Buttons: the request's own first, then the DIAN query, which always goes.
        html.Append("<tr>\n<td align=\"center\" style=\"padding: 24px 32px 28px;\">\n");
        if (request.HtmlButtons is not null)
        {
            html.Append(request.HtmlButtons);
        }

        html.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" align=\"center\">\n<tr>\n")
            .Append($"<td align=\"center\" bgcolor=\"{ButtonColor}\" style=\"border-radius: 6px; background-color: {ButtonColor};\">")
            .Append($"<a href=\"{Encode(content.DianQueryUrl)}\" target=\"_blank\" style=\"display: inline-block; padding: 12px 28px; ")
            .Append($"font-family: {FontFamily}; font-size: 15px; font-weight: bold; color: #ffffff; text-decoration: none; border-radius: 6px;\">")
            .Append("Verificar en la DIAN</a></td>\n</tr>\n</table>\n</td>\n</tr>\n");

        // Footer: the company contact and the ImpiFact signature.
        html.Append($"<tr>\n<td align=\"center\" style=\"padding: 20px 32px 24px; border-top: 1px solid {BorderColor}; ")
            .Append($"font-family: {FontFamily}; font-size: 12px; line-height: 18px; color: {MutedColor};\">\n");
        if (request.HtmlFooter is not null)
        {
            html.Append(request.HtmlFooter);
        }
        else
        {
            foreach (var line in contact)
            {
                html.Append("<p style=\"margin: 0 0 2px;\">").Append(Encode(line)).Append("</p>\n");
            }
        }

        html.Append($"<p style=\"margin: 12px 0 0; font-size: 11px; color: #9ca3af;\">{signature}</p>\n")
            .Append("</td>\n</tr>\n</table>\n</td>\n</tr>\n</table>\n</body>\n</html>\n");

        string[] text =
        [
            content.CompanyName,
            string.Empty,
            greeting,
            notice,
            string.Empty,
            $"{label}: {content.FullNumber}",
            $"Fecha: {date}",
            $"Total: {total}",
            string.Empty,
            $"Verificar en la DIAN: {content.DianQueryUrl}",
            attachedNotice,
            string.Empty,
            "--",
            .. contact,
            signature,
            string.Empty,
        ];
        return (html.ToString(), string.Join('\n', text));
    }

    /// <summary>
    /// Label of the document card and the phrase of «Le enviamos …» for the DIAN document type code; any other code
    /// reads as a generic electronic document.
    /// </summary>
    private static (string Label, string Sentence) KindOf(string typeCode) => typeCode switch
    {
        "01" or "03" or "04" => ("Factura", "su factura electrónica de venta"),
        "02" => ("Factura de exportación", "su factura electrónica de exportación"),
        "91" => ("Nota crédito", "su nota crédito electrónica"),
        "92" => ("Nota débito", "su nota débito electrónica"),
        "05" => ("Documento soporte", "el documento soporte electrónico"),
        "95" => ("Nota de ajuste", "la nota de ajuste al documento soporte electrónico"),
        _ => ("Documento", "su documento electrónico"),
    };

    /// <summary>Footer lines: address · municipality, then phone · email; blank parts and empty lines are left out.</summary>
    private static string[] ContactLines(DocumentEmailContent content) =>
        new[] { Join(content.CompanyAddress, content.CompanyMunicipality), Join(content.CompanyPhone, content.CompanyEmail) }
            .Where(line => line.Length > 0)
            .ToArray();

    private static string Join(params string?[] parts) =>
        string.Join(Separator, parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim()));

    /// <summary>
    /// Escapa solo los caracteres especiales de HTML (<c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c> y las comillas); las
    /// letras con tilde y la ñ quedan tal cual porque el correo va en UTF-8.
    /// </summary>
    private static string Encode(string text) => new StringBuilder(text)
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;")
        .ToString();

    /// <summary>Nombre sin extensión de la única entrada del ZIP enviado a la DIAN; nulo si no se puede leer.</summary>
    private static string? EntryName(byte[]? zip)
    {
        if (zip is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            return archive.Entries is [var entry] && Path.GetFileNameWithoutExtension(entry.FullName) is { Length: > 2 } name
                && EntryPrefixes.Any(tag => name.StartsWith(tag, StringComparison.Ordinal))
                ? name
                : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static void Add(ZipArchive archive, string name, byte[] content)
    {
        using var stream = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(content);
    }
}
