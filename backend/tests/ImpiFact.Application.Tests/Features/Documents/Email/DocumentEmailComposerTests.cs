using System.IO.Compression;
using System.Text;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Email;
using ImpiFact.Application.Features.Documents.Email;

namespace ImpiFact.Application.Tests.Features.Documents.Email;

/// <summary>
/// Asunto, adjunto y cuerpo del correo del documento aceptado: asunto
/// <c>NIT;nombre;prefijonúmero;código del tipo;nombre</c> (InvoiceMail), un ZIP <c>{ad…}.zip</c> con el
/// AttachedDocument y el PDF renombrado <c>{ad…}.pdf</c> (DocumentTrait::zipEmail) y el cuerpo con la marca del emisor:
/// logo, tarjeta del documento, botón «Verificar en la DIAN» y contacto de la empresa.
/// </summary>
public sealed class DocumentEmailComposerTests
{
    private const string AdName = "ad08200000010002600000001";

    [Test]
    public void The_subject_is_built_exactly_as_ApiDian_builds_it() =>
        Assert.That(DocumentEmailComposer.Subject("900000001", "EMPRESA SAS", "SETP990000001", "01"),
            Is.EqualTo("900000001;EMPRESA SAS;SETP990000001;01;EMPRESA SAS"));

    [Test]
    public void The_attached_document_name_comes_from_the_xml_sent_to_the_DIAN() =>
        Assert.That(DocumentEmailComposer.AttachedDocumentName(null, Zip("fv08200000010002600000001.xml"), "SETP990000001"),
            Is.EqualTo(AdName));

    [TestCase("nc08200000010002600000003.xml", "ad08200000010002600000003")]
    [TestCase("nd08200000010002600000004.xml", "ad08200000010002600000004")]
    public void Notes_get_the_ad_prefix_too(string entry, string expected) =>
        Assert.That(DocumentEmailComposer.AttachedDocumentName(null, Zip(entry), "NC1"), Is.EqualTo(expected));

    // The PHP replaces dse and then nd → ad and ads → ad (SupportDocumentController 364, SdCreditNoteController 330).
    [TestCase("dse08200000010002600000005.xml", "ad08200000010002600000005")]
    [TestCase("nds08200000010002600000006.xml", "ad08200000010002600000006")]
    public void The_support_document_and_its_adjustment_note_get_the_ad_prefix_too(string entry, string expected) =>
        Assert.That(DocumentEmailComposer.AttachedDocumentName(null, Zip(entry), "SEDS1"), Is.EqualTo(expected));

    [Test]
    public void Atacheddocument_name_prefix_goes_before_the_name() =>
        Assert.That(DocumentEmailComposer.AttachedDocumentName("PRE-", Zip("fv08200000010002600000001.xml"), "SETP990000001"),
            Is.EqualTo("PRE-" + AdName));

    [Test]
    public void Without_a_sent_zip_the_name_falls_back_to_the_document_number() =>
        Assert.That(DocumentEmailComposer.AttachedDocumentName(null, null, "SETP990000001"), Is.EqualTo("ad-SETP990000001"));

    [Test]
    public void The_attachment_is_a_zip_with_the_attached_document_and_the_pdf_under_the_same_name()
    {
        var xml = Encoding.UTF8.GetBytes("<AttachedDocument/>");
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7");

        var attachment = DocumentEmailComposer.Attachment(AdName, xml, pdf);

        using var archive = new ZipArchive(new MemoryStream(attachment.Content), ZipArchiveMode.Read);
        Assert.Multiple(() =>
        {
            Assert.That(attachment.FileName, Is.EqualTo(AdName + ".zip"));
            Assert.That(attachment.ContentType, Is.EqualTo("application/zip"));
            Assert.That(archive.Entries.Select(entry => entry.FullName), Is.EqualTo(new[] { AdName + ".xml", AdName + ".pdf" }));
            Assert.That(Read(archive.GetEntry(AdName + ".xml")!), Is.EqualTo(xml));
            Assert.That(Read(archive.GetEntry(AdName + ".pdf")!), Is.EqualTo(pdf));
        });
    }

    [Test]
    public void The_body_greets_the_buyer_and_shows_the_document_card()
    {
        var (html, text) = DocumentEmailComposer.Body(Content(), DocumentEmailRequest.None);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.StartWith("<!doctype html>\n<html lang=\"es\">"));
            Assert.That(html, Does.Contain("<title>Factura SETP990001005 de ACUÑA OBANDO SANTIAGO</title>"));
            Assert.That(html, Does.Contain("Hola, CLIENTE S.A.S."));
            Assert.That(html, Does.Contain("Le enviamos su factura electrónica de venta."));
            Assert.That(html, Does.Contain(">Factura</td>"));
            Assert.That(html, Does.Contain(">SETP990001005</td>"));
            Assert.That(html, Does.Contain(">25/11/2026</td>"));
            Assert.That(html, Does.Contain(">$ 10.000,00</td>"));
            Assert.That(html, Does.Contain("href=\"https://catalogo-vpfe-hab.dian.gov.co/document/searchqr?documentkey=abc123\""));
            Assert.That(html, Does.Contain(">Verificar en la DIAN</a>"));
            Assert.That(html, Does.Contain("Adjunto: PDF y XML (ZIP)"));
            Assert.That(html, Does.Not.Contain("color: red"), "The old red PDF label is gone.");
            Assert.That(html, Does.Not.Contain("border-radius: 50px"), "The old pill button is gone.");
            Assert.That(text, Is.EqualTo(string.Join('\n',
                "ACUÑA OBANDO SANTIAGO",
                string.Empty,
                "Hola, CLIENTE S.A.S.",
                "Le enviamos su factura electrónica de venta.",
                string.Empty,
                "Factura: SETP990001005",
                "Fecha: 25/11/2026",
                "Total: $ 10.000,00",
                string.Empty,
                "Verificar en la DIAN: https://catalogo-vpfe-hab.dian.gov.co/document/searchqr?documentkey=abc123",
                "Adjunto: PDF y XML (ZIP)",
                string.Empty,
                "--",
                "Carrera 8i # 66bn 38 · Popayán",
                "3217775042 · empresa@example.com",
                "Enviado con ImpiFact",
                string.Empty)));
        });
    }

    [TestCase("01", "Factura", "su factura electrónica de venta")]
    [TestCase("02", "Factura de exportación", "su factura electrónica de exportación")]
    [TestCase("03", "Factura", "su factura electrónica de venta")]
    [TestCase("04", "Factura", "su factura electrónica de venta")]
    [TestCase("91", "Nota crédito", "su nota crédito electrónica")]
    [TestCase("92", "Nota débito", "su nota débito electrónica")]
    [TestCase("05", "Documento soporte", "el documento soporte electrónico")]
    [TestCase("95", "Nota de ajuste", "la nota de ajuste al documento soporte electrónico")]
    [TestCase("99", "Documento", "su documento electrónico")]
    public void The_document_kind_is_named_in_Spanish(string typeCode, string label, string sentence)
    {
        var (html, text) = DocumentEmailComposer.Body(Content() with { DocumentTypeCode = typeCode }, DocumentEmailRequest.None);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain($"Le enviamos {sentence}."));
            Assert.That(html, Does.Contain($">{label}</td>"));
            Assert.That(text, Does.Contain($"{label}: SETP990001005"));
        });
    }

    [Test]
    public void The_total_is_formatted_in_Colombian_pesos() =>
        Assert.That(DocumentEmailComposer.Body(Content() with { Total = 1234567.891m }, DocumentEmailRequest.None).Html,
            Does.Contain(">$ 1.234.567,89</td>"));

    [Test]
    public void The_company_logo_goes_inline_through_its_content_id()
    {
        var logo = new CompanyLogoImage([0x89, 0x50, 0x4E, 0x47], CompanyLogoFormat.Png);

        var (html, _) = DocumentEmailComposer.Body(Content() with { Logo = logo }, DocumentEmailRequest.None);
        var inline = DocumentEmailComposer.InlineLogo(logo);

        Assert.Multiple(() =>
        {
            Assert.That(inline, Is.Not.Null);
            Assert.That(inline!.ContentId, Is.Not.Null.And.Not.Empty);
            Assert.That(inline.ContentType, Is.EqualTo(CompanyLogoFormat.Png));
            Assert.That(inline.FileName, Is.EqualTo("logo.png"));
            Assert.That(inline.Content, Is.EqualTo(logo.Content));
            Assert.That(html, Does.Contain($"<img src=\"cid:{inline.ContentId}\""));
            Assert.That(html, Does.Contain("alt=\"ACUÑA OBANDO SANTIAGO\""));
            Assert.That(html, Does.Not.Contain("data:"), "Gmail blocks data: images.");
        });
    }

    [Test]
    public void A_jpeg_logo_keeps_its_type_and_extension()
    {
        var inline = DocumentEmailComposer.InlineLogo(new CompanyLogoImage([0xFF, 0xD8, 0xFF], CompanyLogoFormat.Jpeg));

        Assert.That((inline?.FileName, inline?.ContentType), Is.EqualTo(("logo.jpg", CompanyLogoFormat.Jpeg)));
    }

    [Test]
    public void Without_a_logo_the_header_shows_only_the_company_name()
    {
        var (html, _) = DocumentEmailComposer.Body(Content(), DocumentEmailRequest.None);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Not.Contain("<img"));
            Assert.That(html, Does.Contain(">ACUÑA OBANDO SANTIAGO</td>"));
            Assert.That(DocumentEmailComposer.InlineLogo(null), Is.Null);
        });
    }

    [Test]
    public void The_footer_lists_the_company_contact_and_the_ImpiFact_signature()
    {
        var (html, _) = DocumentEmailComposer.Body(Content(), DocumentEmailRequest.None);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain(">Carrera 8i # 66bn 38 · Popayán<"));
            Assert.That(html, Does.Contain(">3217775042 · empresa@example.com<"));
            Assert.That(html, Does.Contain("Enviado con ImpiFact"));
        });
    }

    [Test]
    public void Missing_contact_parts_are_left_out_without_stray_separators()
    {
        var content = Content() with { CompanyAddress = " ", CompanyMunicipality = "Popayán", CompanyPhone = "", CompanyEmail = "empresa@example.com" };

        var (html, text) = DocumentEmailComposer.Body(content, DocumentEmailRequest.None);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain(">Popayán<"));
            Assert.That(html, Does.Contain(">empresa@example.com<"));
            Assert.That(html, Does.Not.Contain(" · "));
            Assert.That(text, Does.Contain("\nPopayán\nempresa@example.com\nEnviado con ImpiFact\n"));
        });
    }

    [Test]
    public void Without_any_contact_data_the_footer_keeps_only_the_signature()
    {
        var content = Content() with { CompanyAddress = "", CompanyMunicipality = null, CompanyPhone = "", CompanyEmail = "" };

        var (_, text) = DocumentEmailComposer.Body(content, DocumentEmailRequest.None);

        Assert.That(text, Does.EndWith("Adjunto: PDF y XML (ZIP)\n\n--\nEnviado con ImpiFact\n"));
    }

    [Test]
    public void The_document_and_company_data_are_html_escaped()
    {
        var content = Content() with
        {
            CompanyName = "A&B <Comercial>", CustomerName = "Cliente \"<b>\" & Hijos", CompanyAddress = "Calle <1>", CompanyEmail = "a&b@example.com",
        };

        var (html, text) = DocumentEmailComposer.Body(content, DocumentEmailRequest.None);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("A&amp;B &lt;Comercial&gt;"));
            Assert.That(html, Does.Contain("Hola, Cliente &quot;&lt;b&gt;&quot; &amp; Hijos"));
            Assert.That(html, Does.Contain("Calle &lt;1&gt;"));
            Assert.That(html, Does.Contain("a&amp;b@example.com"));
            Assert.That(html, Does.Not.Contain("<Comercial>").And.Not.Contain("<b>"));
            Assert.That(text, Does.Contain("Hola, Cliente \"<b>\" & Hijos"), "The plain text is not escaped.");
        });
    }

    [Test]
    public void The_logo_alt_text_is_escaped_too() =>
        Assert.That(DocumentEmailComposer.Body(
                Content() with { CompanyName = "A\"B", Logo = new CompanyLogoImage([1], CompanyLogoFormat.Png) }, DocumentEmailRequest.None).Html,
            Does.Contain("alt=\"A&quot;B\""));

    [Test]
    public void The_html_of_the_request_replaces_each_part_of_the_body()
    {
        var request = DocumentEmailRequest.None with
        {
            HtmlHeader = "<h1>Own header</h1>", HtmlBody = "<p>Own body</p>", HtmlButtons = "<a>Own button</a>", HtmlFooter = "<p>Own footer</p>",
        };

        var (html, _) = DocumentEmailComposer.Body(Content(), request);

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("<h1>Own header</h1>"));
            Assert.That(html, Does.Contain("<p>Own body</p>"));
            Assert.That(html, Does.Contain("<a>Own button</a>"));
            Assert.That(html, Does.Contain("<p>Own footer</p>"));
            Assert.That(html, Does.Not.Contain("Hola, "), "html_header replaces the greeting.");
            Assert.That(html, Does.Not.Contain("$ 10.000,00"), "html_body replaces the document card.");
            Assert.That(html, Does.Not.Contain("Carrera 8i"), "html_footer replaces the company contact.");
            Assert.That(html, Does.Contain(">Verificar en la DIAN</a>"), "The DIAN button always stays.");
            Assert.That(html, Does.Contain("Enviado con ImpiFact"));
            Assert.That(html.IndexOf("<a>Own button</a>", StringComparison.Ordinal),
                Is.LessThan(html.IndexOf(">Verificar en la DIAN</a>", StringComparison.Ordinal)), "Own buttons go before the DIAN button.");
        });
    }

    private static DocumentEmailContent Content() => new(
        CompanyName: "ACUÑA OBANDO SANTIAGO",
        CustomerName: "CLIENTE S.A.S.",
        DocumentTypeCode: "01",
        FullNumber: "SETP990001005",
        IssueDate: new DateOnly(2026, 11, 25),
        Total: 10000m,
        DianQueryUrl: "https://catalogo-vpfe-hab.dian.gov.co/document/searchqr?documentkey=abc123",
        CompanyAddress: "Carrera 8i # 66bn 38",
        CompanyMunicipality: "Popayán",
        CompanyPhone: "3217775042",
        CompanyEmail: "empresa@example.com",
        Logo: null);

    private static byte[] Zip(string entryName)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = archive.CreateEntry(entryName).Open();
            stream.Write("<Invoice/>"u8);
        }

        return buffer.ToArray();
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
