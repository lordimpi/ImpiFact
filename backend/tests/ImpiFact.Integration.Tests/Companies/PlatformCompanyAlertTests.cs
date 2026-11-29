using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Companies;
using ImpiFact.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using static ImpiFact.Integration.Tests.Companies.CompanyApiTests;

namespace ImpiFact.Integration.Tests.Companies;

/// <summary>
/// Company alerts of the platform screen (phase 7b, T1a, S3.1): each company of <c>GET /api/v1/platform/companies</c>
/// carries its alerts in a fixed order, the <c>alert</c> filter keeps the cursor paging, <c>/alerts</c> counts them and
/// <c>/export.csv</c> and <c>/export.xlsx</c> download them. The clock of the host is fixed at
/// <see cref="CompaniesHost.Now"/> (15-jan-2026, so «today» in Colombia is 15-jan and «today + 30» is 14-feb).
/// </summary>
[Category("Integration")]
public sealed class PlatformCompanyAlertTests
{
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static readonly DateTimeOffset Now = CompaniesHost.Now;

    private static CompanyApiFactory Api => CompaniesHost.Api;

    [Test]
    public async Task Each_company_lists_its_alerts_in_a_fixed_order()
    {
        var token = Token();
        using var platform = await PlatformAsync();
        // 31 days left in the Colombian calendar (15-feb, 00:00 in Colombia): not expiring yet.
        await CompanyAsync(platform, $"A {token} sin alertas", new Setup { CertificateNotAfter = new DateTimeOffset(2026, 2, 15, 5, 0, 0, TimeSpan.Zero) });
        await CompanyAsync(platform, $"B {token} vencido", new Setup { CertificateNotAfter = Now.AddSeconds(-1) });
        // 30 days left (14-feb, 23:00 in Colombia): the widest notice threshold.
        await CompanyAsync(platform, $"C {token} por vencer", new Setup { CertificateNotAfter = new DateTimeOffset(2026, 2, 15, 4, 59, 0, TimeSpan.Zero) });
        await CompanyAsync(platform, $"D {token} sin certificado", new Setup { CertificateActive = false });
        await CompanyAsync(platform, $"E {token} sin software", new Setup { SoftwareEnvironment = null });
        await CompanyAsync(platform, $"F {token} resolucion en otro ambiente", new Setup { InvoiceEnvironment = 1, SoftwareEnvironment = 1 });
        await CompanyAsync(platform, $"G {token} sin fila de ambiente", new Setup { InvoiceEnvironment = null });
        await CompanyAsync(platform, $"H {token} pocos numeros", new Setup { RangeTo = 100, NextNumber = 92 });
        await CompanyAsync(platform, $"I {token} diez por ciento", new Setup { RangeTo = 100, NextNumber = 91 });
        await CompanyAsync(platform, $"J {token} resolucion por vencer", new Setup { ValidTo = new DateOnly(2026, 2, 13) });
        await CompanyAsync(platform, $"K {token} resolucion a 30 dias", new Setup { ValidTo = new DateOnly(2026, 2, 14) });
        await CompanyAsync(platform, $"L {token} nada", new Setup { CertificateNotAfter = null, SoftwareEnvironment = null, ResolutionEnvironment = null });
        await CompanyAsync(platform, $"M {token} todo", new Setup { CertificateNotAfter = Now.AddDays(-3), SoftwareEnvironment = null, NextNumber = 950 });

        using var response = await platform.GetAsync($"/api/v1/platform/companies?search={token}&limit=100");

        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        var alerts = JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray()
            .ToDictionary(item => item.GetProperty("name").GetString()![..1], item => Strings(item.GetProperty("alerts")));
        Assert.Multiple(() =>
        {
            Assert.That(alerts.Keys, Is.EqualTo(new[] { "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M" }));
            Assert.That(alerts["A"], Is.Empty, "31 days left is not expiring.");
            Assert.That(alerts["B"], Is.EqualTo(new[] { "certificate_expired" }));
            Assert.That(alerts["C"], Is.EqualTo(new[] { "certificate_expiring" }));
            Assert.That(alerts["D"], Is.EqualTo(new[] { "no_certificate" }), "Only an inactive certificate.");
            Assert.That(alerts["E"], Is.EqualTo(new[] { "incomplete_setup" }));
            Assert.That(alerts["F"], Is.EqualTo(new[] { "incomplete_setup" }), "The invoice resolution is in habilitation, the invoice family in production.");
            Assert.That(alerts["G"], Is.Empty, "Without an environment row the family is in habilitation.");
            Assert.That(alerts["H"], Is.EqualTo(new[] { "resolution_alert" }), "9 numbers left of 100.");
            Assert.That(alerts["I"], Is.Empty, "10 numbers left of 100 is not under 10 %.");
            Assert.That(alerts["J"], Is.EqualTo(new[] { "resolution_alert" }), "29 days of validity left.");
            Assert.That(alerts["K"], Is.Empty, "30 days of validity left.");
            Assert.That(alerts["L"], Is.EqualTo(new[] { "no_certificate", "incomplete_setup" }));
            Assert.That(alerts["M"], Is.EqualTo(new[] { "certificate_expired", "incomplete_setup", "resolution_alert" }));
        });
    }

    [Test]
    public async Task An_expired_resolution_or_one_without_issued_numbers_follows_the_same_rule()
    {
        var token = Token();
        using var platform = await PlatformAsync();
        await CompanyAsync(platform, $"A {token} resolucion vencida", new Setup { ValidTo = new DateOnly(2026, 1, 14) });
        await CompanyAsync(platform, $"B {token} sin vigencia", new Setup { ValidTo = null, RangeTo = 5 });
        await CompanyAsync(platform, $"C {token} agotada", new Setup { NextNumber = 1001 });

        using var json = await Json(await platform.GetAsync($"/api/v1/platform/companies?search={token}"));

        var alerts = json.RootElement.GetProperty("items").EnumerateArray().Select(item => Strings(item.GetProperty("alerts"))).ToList();
        Assert.That(alerts, Is.EqualTo(new[]
        {
            new[] { "resolution_alert" },
            [],
            new[] { "resolution_alert" },
        }), "Without a sequence the next number is the start of the range: 5 of 5 left.");
    }

    [Test]
    public async Task The_alert_filter_keeps_only_matching_companies_and_pages_by_cursor()
    {
        var token = Token();
        using var platform = await PlatformAsync();
        await CompanyAsync(platform, $"zeta {token}", new Setup { CertificateNotAfter = Now.AddDays(-1) });
        await CompanyAsync(platform, $"Alfa {token}", new Setup { CertificateNotAfter = Now.AddDays(-1), SoftwareEnvironment = null });
        await CompanyAsync(platform, $"beta {token}", new Setup());
        await CompanyAsync(platform, $"Gama {token}", new Setup { CertificateNotAfter = Now.AddDays(-10) });

        using var first = await platform.GetAsync($"/api/v1/platform/companies?search={token}&alert=certificate_expired&limit=2");
        var firstBody = await first.Content.ReadAsStringAsync();
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK), firstBody);
        var page1 = JsonDocument.Parse(firstBody).RootElement;
        var cursor = page1.GetProperty("next_cursor").GetString()!;
        using var second = await Json(await platform.GetAsync(
            $"/api/v1/platform/companies?search={token}&alert=certificate_expired&limit=2&cursor={Uri.EscapeDataString(cursor)}"));
        var page2 = second.RootElement;
        using var incomplete = await Json(await platform.GetAsync($"/api/v1/platform/companies?search={token}&alert=incomplete_setup"));

        Assert.Multiple(() =>
        {
            Assert.That(Names(page1), Is.EqualTo(new[] { $"Alfa {token}", $"Gama {token}" }));
            Assert.That(Names(page2), Is.EqualTo(new[] { $"zeta {token}" }));
            Assert.That(page2.GetProperty("next_cursor").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(Strings(page1.GetProperty("items")[0].GetProperty("alerts")), Is.EqualTo(new[] { "certificate_expired", "incomplete_setup" }),
                "The filter does not hide the other alerts of the company.");
            Assert.That(Names(incomplete.RootElement), Is.EqualTo(new[] { $"Alfa {token}" }));
        });
    }

    [TestCase("no_certificate", "B")]
    [TestCase("certificate_expiring", "C")]
    [TestCase("resolution_alert", "D")]
    public async Task Every_alert_value_filters_the_list(string alert, string expected)
    {
        var token = Token();
        using var platform = await PlatformAsync();
        await CompanyAsync(platform, $"A {token}", new Setup());
        await CompanyAsync(platform, $"B {token}", new Setup { CertificateNotAfter = null });
        await CompanyAsync(platform, $"C {token}", new Setup { CertificateNotAfter = Now.AddDays(10) });
        await CompanyAsync(platform, $"D {token}", new Setup { NextNumber = 999 });

        using var json = await Json(await platform.GetAsync($"/api/v1/platform/companies?search={token}&alert={alert}"));

        Assert.That(Names(json.RootElement), Is.EqualTo(new[] { $"{expected} {token}" }));
    }

    [Test]
    public async Task The_alert_counts_follow_the_search()
    {
        var token = Token();
        using var platform = await PlatformAsync();
        await CompanyAsync(platform, $"A {token}", new Setup());
        await CompanyAsync(platform, $"B {token}", new Setup { CertificateNotAfter = Now.AddDays(-1), SoftwareEnvironment = null });
        await CompanyAsync(platform, $"C {token}", new Setup { CertificateNotAfter = Now.AddDays(-1) });
        await CompanyAsync(platform, $"D {token}", new Setup { CertificateNotAfter = Now.AddDays(5), NextNumber = 995 });
        await CompanyAsync(platform, $"E {token}", new Setup { CertificateNotAfter = null, ResolutionEnvironment = null });

        using var response = await platform.GetAsync($"/api/v1/platform/companies/alerts?search={token}");
        var body = await response.Content.ReadAsStringAsync();
        using var none = await Json(await platform.GetAsync($"/api/v1/platform/companies/alerts?search=no-{token}"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        var counts = JsonDocument.Parse(body).RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(counts.GetProperty("total").GetInt32(), Is.EqualTo(5));
            Assert.That(counts.GetProperty("certificate_expired").GetInt32(), Is.EqualTo(2));
            Assert.That(counts.GetProperty("certificate_expiring").GetInt32(), Is.EqualTo(1));
            Assert.That(counts.GetProperty("no_certificate").GetInt32(), Is.EqualTo(1));
            Assert.That(counts.GetProperty("incomplete_setup").GetInt32(), Is.EqualTo(2));
            Assert.That(counts.GetProperty("resolution_alert").GetInt32(), Is.EqualTo(1));
            Assert.That(none.RootElement.GetProperty("total").GetInt32(), Is.Zero, "No company matches: every count is zero.");
            Assert.That(none.RootElement.GetProperty("resolution_alert").GetInt32(), Is.Zero);
        });
    }

    [Test]
    public async Task The_csv_export_has_spanish_headers_the_alert_labels_and_only_the_filtered_companies()
    {
        var token = Token();
        using var platform = await PlatformAsync();
        var alfa = await CompanyAsync(platform, $"Alfa {token}", new Setup { CertificateNotAfter = null, SoftwareEnvironment = null });
        await CompanyAsync(platform, $"Beta {token}", new Setup());
        var gama = await CompanyAsync(platform, $"Gama; {token}", new Setup { CertificateNotAfter = null });
        await AssignPlanAsync(platform, gama.Nit, token);

        using var response = await platform.GetAsync($"/api/v1/platform/companies/export.csv?search={token}&alert=no_certificate");

        var bytes = await response.Content.ReadAsByteArrayAsync();
        var text = Encoding.UTF8.GetString(bytes);
        var lines = text.TrimStart('﻿').Split("\r\n");
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
            Assert.That(response.Content.Headers.ContentType!.MediaType, Is.EqualTo("text/csv"));
            Assert.That(response.Content.Headers.ContentType.CharSet, Is.EqualTo("utf-8"));
            Assert.That(response.Content.Headers.ContentDisposition!.FileName?.Trim('"'), Is.EqualTo("empresas.csv"));
            Assert.That(bytes.Take(3), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }), "UTF-8 with BOM.");
            Assert.That(lines, Is.EqualTo(new[]
            {
                "Razón social;NIT;Correo;Plan;Estado;Alertas",
                $"Alfa {token};{alfa.Nit}-{alfa.Dv};{alfa.Nit}@example.com;;Activa;Sin certificado, Configuración incompleta",
                $"\"Gama; {token}\";{gama.Nit}-{gama.Dv};{gama.Nit}@example.com;Plan {token};Activa;Sin certificado",
                "",
            }), "Ordered like the list; a name with a semicolon goes between quotes.");
        });
    }

    [Test]
    public async Task The_xlsx_export_has_the_csv_columns_in_one_sheet()
    {
        var token = Token();
        using var platform = await PlatformAsync();
        var alfa = await CompanyAsync(platform, $"Alfa {token}", new Setup { CertificateNotAfter = Now.AddDays(-1), NextNumber = 999 });
        var beta = await CompanyAsync(platform, $"Beta {token}", new Setup { CertificateNotAfter = Now.AddDays(20) });
        using (var deactivated = await platform.PostAsync($"/api/v1/platform/companies/{beta.Nit}/deactivate", null))
        {
            Assert.That(deactivated.StatusCode, Is.EqualTo(HttpStatusCode.OK), await deactivated.Content.ReadAsStringAsync());
        }

        using var response = await platform.GetAsync($"/api/v1/platform/companies/export.xlsx?search={token}");

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), Encoding.UTF8.GetString(bytes));
        using var stream = new MemoryStream(bytes);
        using var document = SpreadsheetDocument.Open(stream, isEditable: false);
        var part = document.WorkbookPart!;
        var rows = part.WorksheetParts.Single().Worksheet!.Descendants<Row>().Select(Texts).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(response.Content.Headers.ContentType!.MediaType, Is.EqualTo(XlsxType));
            Assert.That(response.Content.Headers.ContentDisposition!.FileName?.Trim('"'), Is.EqualTo("empresas.xlsx"));
            Assert.That(part.Workbook!.Sheets!.Elements<Sheet>().Select(sheet => sheet.Name!.Value), Is.EqualTo(new[] { "Empresas" }));
            Assert.That(rows, Is.EqualTo(new[]
            {
                new string?[] { "Razón social", "NIT", "Correo", "Plan", "Estado", "Alertas" },
                [$"Alfa {token}", $"{alfa.Nit}-{alfa.Dv}", $"{alfa.Nit}@example.com", null, "Activa", "Certificado vencido, Resolución por agotar o vencer"],
                [$"Beta {token}", $"{beta.Nit}-{beta.Dv}", $"{beta.Nit}@example.com", null, "Inactiva", "Certificado por vencer"],
            }));
        });
    }

    [TestCase("/api/v1/platform/companies?alert=expired")]
    [TestCase("/api/v1/platform/companies/export.csv?alert=CERTIFICATE_EXPIRED")]
    [TestCase("/api/v1/platform/companies/export.xlsx?alert=todas")]
    public async Task An_unknown_alert_answers_422(string path)
    {
        using var platform = await PlatformAsync();

        using var response = await platform.GetAsync(path);

        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity), body);
        Assert.That(JsonDocument.Parse(body).RootElement.GetProperty("errors").GetProperty("alert")[0].GetString(), Is.EqualTo("alert es inválido."));
    }

    [TestCase("/api/v1/platform/companies/alerts?search=")]
    [TestCase("/api/v1/platform/companies/export.csv")]
    [TestCase("/api/v1/platform/companies/export.xlsx")]
    public async Task A_too_long_search_answers_422(string path)
    {
        using var platform = await PlatformAsync();

        using var response = await platform.GetAsync(path + (path.Contains('?') ? "" : "?search=") + new string('a', 101));

        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity), body);
        Assert.That(JsonDocument.Parse(body).RootElement.GetProperty("errors").GetProperty("search")[0].GetString(),
            Is.EqualTo("search no debe ser mayor que 100 caracteres."));
    }

    [TestCase("/api/v1/platform/companies/alerts")]
    [TestCase("/api/v1/platform/companies/export.csv")]
    [TestCase("/api/v1/platform/companies/export.xlsx")]
    public async Task Only_platform_credentials_count_or_export_the_companies(string path)
    {
        var (company, _) = await CreateCompanyAsync();
        using var withoutPlatform = await Api.ClientWithNewKeyAsync(null, ApiScopes.DocumentsRead);

        using var companyKey = await company.GetAsync(path);
        using var otherScope = await withoutPlatform.GetAsync(path);

        Assert.Multiple(() =>
        {
            Assert.That(companyKey.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(otherScope.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    /// <summary>Text of the six cells of a row; an empty cell is not written, so it reads as null.</summary>
    private static string?[] Texts(Row row)
    {
        var texts = new string?[6];
        foreach (var cell in row.Elements<Cell>())
        {
            texts[cell.CellReference!.Value![0] - 'A'] = cell.DataType?.Value == CellValues.InlineString ? cell.InlineString!.InnerText : null;
        }

        return texts;
    }

    private static string Token() => "t" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    private static Task<HttpClient> PlatformAsync() => Api.ClientWithNewKeyAsync(null, ApiScopes.Platform);

    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(value => value.GetString()!)];

    private static string[] Names(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("name").GetString()!)];

    private static async Task AssignPlanAsync(HttpClient platform, string nit, string token)
    {
        var planId = RandomNumberGenerator.GetInt32(500, 1000);
        using (var plan = await platform.PutAsJsonAsync($"/api/v1/plans/{planId}", new { name = $"Plan {token}", qty_docs_invoice = 100, qty_docs_payroll = 0, qty_docs_radian = 0, qty_docs_ds = 0, period = 1 }))
        {
            Assert.That(plan.StatusCode, Is.EqualTo(HttpStatusCode.OK), await plan.Content.ReadAsStringAsync());
        }

        using var assigned = await platform.PutAsJsonAsync($"/api/v1/companies/{nit}/plan", new { plan_id = planId });
        Assert.That(assigned.StatusCode, Is.EqualTo(HttpStatusCode.OK), await assigned.Content.ReadAsStringAsync());
    }

    /// <summary>Creates the company through the API and stores its certificate, environment, software and resolution.</summary>
    private static async Task<(Guid Id, string Nit, string Dv)> CompanyAsync(HttpClient platform, string name, Setup setup)
    {
        var (nit, dv) = CompaniesHost.NewNit();
        Guid id;
        using (var response = await platform.PostAsJsonAsync($"/api/v1/companies/{nit}/{dv}", CompanyBody(nit, businessName: name)))
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
            using var json = await Json(response);
            id = json.RootElement.GetProperty("company").GetProperty("id").GetGuid();
        }

        await using var scope = Api.OpenScope(null, null, ActorType.System);
        var invoiceEnvironment = await Rows<CompanyEnvironment>(scope.Db, id).SingleOrDefaultAsync(row => row.DocumentKind == DocumentKind.Invoice);
        if (setup.InvoiceEnvironment is { } environment)
        {
            if (invoiceEnvironment is null)
            {
                scope.Db.Add(new CompanyEnvironment { CompanyId = id, DocumentKind = DocumentKind.Invoice, TypeEnvironmentId = environment });
            }
            else
            {
                invoiceEnvironment.TypeEnvironmentId = environment;
            }
        }
        else if (invoiceEnvironment is not null)
        {
            scope.Db.Remove(invoiceEnvironment);
        }

        if (setup.CertificateNotAfter is { } notAfter)
        {
            scope.Db.Add(new Certificate
            {
                CompanyId = id,
                Name = "firma.p12",
                SecretRef = "certificates/" + Guid.NewGuid().ToString("N"),
                Thumbprint = Convert.ToHexString(Guid.NewGuid().ToByteArray()) + "00000000",
                Subject = "CN=Empresa",
                Issuer = "CN=Emisor",
                NotBefore = notAfter.AddYears(-1),
                NotAfter = notAfter,
                IsActive = setup.CertificateActive,
            });
        }

        if (setup.SoftwareEnvironment is { } softwareEnvironment)
        {
            scope.Db.Add(new CompanySoftware
            {
                CompanyId = id,
                DocumentKind = DocumentKind.Invoice,
                TypeEnvironmentId = softwareEnvironment,
                SoftwareIdentifier = "soft-" + nit,
                PinCipher = "cipher",
                DianUrl = "https://vpfe-hab.dian.gov.co/WcfDianCustomerServices.svc",
            });
        }

        if (setup.ResolutionEnvironment is { } resolutionEnvironment)
        {
            var resolution = new Resolution
            {
                Id = Guid.CreateVersion7(),
                CompanyId = id,
                DocumentTypeId = 1,
                TypeEnvironmentId = resolutionEnvironment,
                Prefix = "SETP",
                ResolutionNumber = "18760000001",
                ResolutionDate = new DateOnly(2025, 1, 1),
                TechnicalKey = "fc8eac422eba16e22ffd8c6f94b3f40a6e38162c",
                RangeFrom = 1,
                RangeTo = setup.RangeTo,
                ValidFrom = new DateOnly(2025, 1, 1),
                ValidTo = setup.ValidTo,
                IsActive = true,
            };
            scope.Db.Add(resolution);
            if (setup.NextNumber is { } next)
            {
                scope.Db.Add(new NumberingSequence { CompanyId = id, ScopeKey = NumberingScope.ForResolution(resolution.Id), NextNumber = next });
            }
        }

        await scope.Db.SaveChangesAsync();
        return (id, nit, dv);
    }

    /// <summary>
    /// What a test company has. The default is a company without alerts: an active certificate valid for 60 more days,
    /// the invoice software and an invoice resolution (1 to 1000, valid until 2027) in habilitation, its current
    /// environment.
    /// </summary>
    private sealed record Setup
    {
        /// <summary>Expiry of the stored certificate; null for no certificate at all.</summary>
        public DateTimeOffset? CertificateNotAfter { get; init; } = Now.AddDays(60);

        public bool CertificateActive { get; init; } = true;

        /// <summary>Environment row of the invoice family; null removes the row.</summary>
        public int? InvoiceEnvironment { get; init; } = 2;

        /// <summary>Environment of the invoice software; null for no software.</summary>
        public int? SoftwareEnvironment { get; init; } = 2;

        /// <summary>Environment of the active invoice resolution; null for no resolution.</summary>
        public int? ResolutionEnvironment { get; init; } = 2;

        public long RangeTo { get; init; } = 1000;

        /// <summary>Next number of the resolution sequence; null for no sequence row.</summary>
        public long? NextNumber { get; init; }

        public DateOnly? ValidTo { get; init; } = new(2027, 1, 1);
    }
}
