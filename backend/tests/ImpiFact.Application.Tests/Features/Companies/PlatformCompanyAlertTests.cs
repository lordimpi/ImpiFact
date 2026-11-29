using System.Text;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Documents;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Application.Features.Companies.ListPlatformCompanies;
using ImpiFact.Application.Features.Maintenance;

namespace ImpiFact.Application.Tests.Features.Companies;

/// <summary>
/// Company alerts of the platform screen (phase 7b, T1a, S3.1): the cut-off dates in the Colombian calendar, the alert
/// names and their fixed order, the alert filter, the counts, the export cap and the export format. The SQL that decides
/// each alert is covered by the integration tests on the three engines.
/// </summary>
public sealed class PlatformCompanyAlertTests
{
    // 22:00 of 14-jan-2026 in Colombia (UTC-5): «today» is still the 14th there.
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 3, 0, 0, TimeSpan.Zero);

    private FakePlatformCompanyReads _reads = null!;

    [SetUp]
    public void SetUp() => _reads = new FakePlatformCompanyReads();

    [Test]
    public async Task The_cut_off_dates_count_days_in_the_colombian_calendar()
    {
        await List(new ListPlatformCompaniesQuery(null, null, null));

        var dates = _reads.LastFilter!.Dates;
        Assert.Multiple(() =>
        {
            Assert.That(dates.Now, Is.EqualTo(Now));
            Assert.That(dates.CertificateExpiringBefore, Is.EqualTo(new DateTimeOffset(2026, 2, 14, 0, 0, 0, TimeSpan.FromHours(-5))),
                "A certificate that expires on 13-feb in Colombia (today + 30) still counts as expiring.");
            Assert.That(dates.ResolutionExpiringBefore, Is.EqualTo(new DateOnly(2026, 2, 13)), "Today + 30 days.");
        });
    }

    [Test]
    public void The_certificate_threshold_is_the_first_notice_of_the_watcher() =>
        Assert.That(PlatformCompanyAlerts.CertificateExpiringDays, Is.EqualTo(CertificateExpiryWatcher.Thresholds[0]));

    [Test]
    public async Task The_list_filters_by_alert_and_names_the_alerts_in_a_fixed_order()
    {
        _reads.Rows.Add(Row("Alfa", PlatformCompanyAlert.ResolutionAlert, PlatformCompanyAlert.CertificateExpired, PlatformCompanyAlert.IncompleteSetup));
        _reads.Rows.Add(Row("Beta"));

        var result = await List(new ListPlatformCompaniesQuery("  alfa ", null, 10, "incomplete_setup"));

        Assert.Multiple(() =>
        {
            Assert.That(_reads.LastFilter!.Alert, Is.EqualTo(PlatformCompanyAlert.IncompleteSetup));
            Assert.That(_reads.LastFilter.Search, Is.EqualTo("alfa"));
            Assert.That(_reads.LastFilter.Take, Is.EqualTo(11));
            Assert.That(result.Value.Items[0].Alerts, Is.EqualTo(new[] { "certificate_expired", "incomplete_setup", "resolution_alert" }));
            Assert.That(result.Value.Items[1].Alerts, Is.Empty);
        });
    }

    [Test]
    public async Task Without_an_alert_the_list_does_not_filter()
    {
        await List(new ListPlatformCompaniesQuery(null, null, null, ""));

        Assert.That(_reads.LastFilter!.Alert, Is.Null);
    }

    [TestCase("certificate_expired", true)]
    [TestCase("certificate_expiring", true)]
    [TestCase("no_certificate", true)]
    [TestCase("incomplete_setup", true)]
    [TestCase("resolution_alert", true)]
    [TestCase(null, true)]
    [TestCase("", true)]
    [TestCase("Certificate_Expired", false)]
    [TestCase("expired", false)]
    [TestCase("certificate_expired,no_certificate", false)]
    public void Only_the_five_alert_names_are_valid(string? alert, bool valid)
    {
        var list = new ListPlatformCompaniesValidator().Validate(new ListPlatformCompaniesQuery(null, null, null, alert));
        var export = new ExportPlatformCompaniesValidator().Validate(new ExportPlatformCompaniesQuery(null, alert));

        Assert.Multiple(() =>
        {
            Assert.That(list.IsValid, Is.EqualTo(valid));
            Assert.That(export.IsValid, Is.EqualTo(valid));
            if (!valid)
            {
                Assert.That(list.Errors.Select(error => (error.PropertyName, error.ErrorMessage)), Is.EqualTo(new[] { ("alert", "alert es inválido.") }));
                Assert.That(export.Errors.Select(error => (error.PropertyName, error.ErrorMessage)), Is.EqualTo(new[] { ("alert", "alert es inválido.") }));
            }
        });
    }

    [Test]
    public void The_counts_and_the_exports_validate_the_search_like_the_list()
    {
        var search = new string('a', 101);

        var counts = new CountPlatformCompanyAlertsValidator().Validate(new CountPlatformCompanyAlertsQuery(search));
        var export = new ExportPlatformCompaniesValidator().Validate(new ExportPlatformCompaniesQuery("a\0", null));

        Assert.Multiple(() =>
        {
            Assert.That(counts.Errors.Select(error => (error.PropertyName, error.ErrorMessage)),
                Is.EqualTo(new[] { ("search", "search no debe ser mayor que 100 caracteres.") }));
            Assert.That(export.Errors.Select(error => (error.PropertyName, error.ErrorMessage)), Is.EqualTo(new[] { ("search", "search es inválido.") }));
        });
    }

    [Test]
    public async Task The_counts_come_from_one_read_with_the_search_and_the_dates()
    {
        _reads.Counts = new PlatformCompanyAlertCounts(9, 1, 2, 3, 4, 5);

        var result = await new CountPlatformCompanyAlertsHandler(_reads, Platform(), new FakeClock(Now))
            .HandleAsync(new CountPlatformCompanyAlertsQuery(" 900 "), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_reads.LastCount, Is.EqualTo(("900", (DateTimeOffset?)Now)));
            Assert.That(result.Value, Is.EqualTo(new PlatformCompanyAlertCountsResponse
            {
                Total = 9, CertificateExpired = 1, CertificateExpiring = 2, NoCertificate = 3, IncompleteSetup = 4, ResolutionAlert = 5,
            }));
        });
    }

    public static IEnumerable<TestCaseData> NotPlatform()
    {
        yield return new TestCaseData(new FakeTenant { CompanyId = Guid.NewGuid(), Actor = ActorType.ApiKey, Scopes = new HashSet<string> { ApiScopes.ConfigWrite } })
            .SetArgDisplayNames("company key");
        yield return new TestCaseData(new FakeTenant { UserId = Guid.NewGuid(), Actor = ActorType.User })
            .SetArgDisplayNames("user without platform scope");
    }

    [TestCaseSource(nameof(NotPlatform))]
    public async Task Only_the_platform_counts_or_exports(FakeTenant tenant)
    {
        var counts = await new CountPlatformCompanyAlertsHandler(_reads, tenant, new FakeClock(Now))
            .HandleAsync(new CountPlatformCompanyAlertsQuery(null), CancellationToken.None);
        var export = await Export(new ExportPlatformCompaniesQuery(null, null), tenant);

        Assert.Multiple(() =>
        {
            Assert.That(counts.Error.Code, Is.EqualTo("company.platform_only"));
            Assert.That(counts.Error.Message, Is.EqualTo("Solo la plataforma puede ver todas las empresas."));
            Assert.That(export.Error.Code, Is.EqualTo("company.platform_only"));
            Assert.That(_reads.LastFilter, Is.Null);
            Assert.That(_reads.LastCount, Is.Null);
        });
    }

    [Test]
    public async Task An_export_over_the_cap_answers_422_before_writing()
    {
        _reads.ReturnTake = true;

        var result = await Export(new ExportPlatformCompaniesQuery("acme", "no_certificate"), Platform());

        Assert.Multiple(() =>
        {
            Assert.That(_reads.LastFilter!.Take, Is.EqualTo(ExportPlatformCompaniesQuery.MaxRows + 1));
            Assert.That(_reads.LastFilter.After, Is.Null);
            Assert.That(_reads.LastFilter.Alert, Is.EqualTo(PlatformCompanyAlert.NoCertificate));
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Code, Is.EqualTo("company.export_too_large"));
            Assert.That(result.Error.Message,
                Is.EqualTo("La exportación tiene más de 50.000 empresas, el máximo. Acote la búsqueda o filtre por una alerta."));
            Assert.That(result.Error.Type, Is.EqualTo(ErrorType.Validation));
        });
    }

    [Test]
    public async Task The_csv_neutralises_formulas_and_quotes_separators()
    {
        _reads.Rows.Add(Row("=HYPERLINK(\"x\")") with { Email = "+57@example.com", PlanName = "Plan \"Pro\"; anual" });

        var export = (await Export(new ExportPlatformCompaniesQuery(null, null), Platform())).Value;
        using var stream = new MemoryStream();
        await export.WriteCsvAsync(stream, CancellationToken.None);

        var lines = Encoding.UTF8.GetString(stream.ToArray()).TrimStart('﻿').Split("\r\n");
        Assert.That(lines[1], Is.EqualTo("\"'=HYPERLINK(\"\"x\"\")\";900123456-7;'+57@example.com;\"Plan \"\"Pro\"\"; anual\";Activa;"),
            "A leading = or + gets an apostrophe; a quote or a semicolon puts the cell between quotes, with its quotes doubled.");
    }

    [Test]
    public async Task The_workbook_gets_the_csv_columns_as_text_and_the_spanish_labels()
    {
        _reads.Rows.Add(Row("Alfa", PlatformCompanyAlert.NoCertificate, PlatformCompanyAlert.CertificateExpiring) with { IsActive = false });
        var spreadsheets = new RecordingSpreadsheetWriter();

        var export = (await Export(new ExportPlatformCompaniesQuery(null, null), Platform(), spreadsheets)).Value;
        await export.WriteXlsxAsync(Stream.Null, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(spreadsheets.SheetName, Is.EqualTo("Empresas"));
            Assert.That(spreadsheets.Columns.Select(column => column.Header), Is.EqualTo(new[] { "Razón social", "NIT", "Correo", "Plan", "Estado", "Alertas" }));
            Assert.That(spreadsheets.Columns.Select(column => column.Kind), Is.All.EqualTo(SpreadsheetCellKind.Text));
            Assert.That(spreadsheets.Rows.Single(), Is.EqualTo(new object?[]
            {
                "Alfa", "900123456-7", "alfa@example.com", null, "Inactiva", "Certificado por vencer, Sin certificado",
            }));
            Assert.That(export.XlsxFileName, Is.EqualTo("empresas.xlsx"));
            Assert.That(export.CsvFileName, Is.EqualTo("empresas.csv"));
        });
    }

    [Test]
    public void Every_alert_has_a_name_and_a_spanish_label()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PlatformCompanyAlerts.Names.Values, Is.EqualTo(new[]
            {
                "certificate_expired", "certificate_expiring", "no_certificate", "incomplete_setup", "resolution_alert",
            }));
            Assert.That(PlatformCompanyAlerts.Labels.Values, Is.EqualTo(new[]
            {
                "Certificado vencido", "Certificado por vencer", "Sin certificado", "Configuración incompleta", "Resolución por agotar o vencer",
            }));
            Assert.That(PlatformCompanyAlerts.Names.Keys, Is.EquivalentTo(Enum.GetValues<PlatformCompanyAlert>()));
        });
    }

    private static FakeTenant Platform() => new() { UserId = Guid.NewGuid(), Actor = ActorType.User, Scopes = new HashSet<string> { ApiScopes.Platform } };

    private static PlatformCompanyRow Row(string name, params PlatformCompanyAlert[] alerts) =>
        new(Guid.NewGuid(), name, name.ToLowerInvariant(), "900123456", "7", $"{name.ToLowerInvariant()}@example.com", true, null, null, alerts);

    private Task<Result<PlatformCompanyListResponse>> List(ListPlatformCompaniesQuery query) =>
        new ListPlatformCompaniesHandler(_reads, Platform(), new FakeClock(Now)).HandleAsync(query, CancellationToken.None);

    private Task<Result<PlatformCompanyExport>> Export(
        ExportPlatformCompaniesQuery query, FakeTenant tenant, ISpreadsheetWriter? spreadsheets = null) =>
        new ExportPlatformCompaniesHandler(_reads, tenant, new FakeClock(Now), spreadsheets ?? new RecordingSpreadsheetWriter())
            .HandleAsync(query, CancellationToken.None);

    private sealed class FakePlatformCompanyReads : IPlatformCompanyReads
    {
        public List<PlatformCompanyRow> Rows { get; } = [];

        public PlatformCompanyAlertCounts Counts { get; set; } = new(0, 0, 0, 0, 0, 0);

        /// <summary>Answers as many rows as the filter asks for, to reach the export cap.</summary>
        public bool ReturnTake { get; set; }

        public PlatformCompanyFilter? LastFilter { get; private set; }

        public (string? Search, DateTimeOffset? Now)? LastCount { get; private set; }

        public Task<IReadOnlyList<PlatformCompanyRow>> ListAsync(PlatformCompanyFilter filter, CancellationToken ct)
        {
            LastFilter = filter;
            IReadOnlyList<PlatformCompanyRow> rows = ReturnTake ? [.. Enumerable.Range(0, filter.Take).Select(index => Row($"E{index}"))] : Rows;
            return Task.FromResult(rows);
        }

        public Task<PlatformCompanyAlertCounts> CountAlertsAsync(string? search, PlatformCompanyAlertDates dates, CancellationToken ct)
        {
            LastCount = (search, dates.Now);
            return Task.FromResult(Counts);
        }
    }

    private sealed class RecordingSpreadsheetWriter : ISpreadsheetWriter
    {
        public string? SheetName { get; private set; }

        public IReadOnlyList<SpreadsheetColumn> Columns { get; private set; } = [];

        public List<object?[]> Rows { get; } = [];

        public async Task WriteAsync(Stream output, string sheetName, IReadOnlyList<SpreadsheetColumn> columns, IAsyncEnumerable<object?[]> rows, CancellationToken ct)
        {
            SheetName = sheetName;
            Columns = columns;
            await foreach (var row in rows.WithCancellation(ct))
            {
                Rows.Add(row);
            }
        }
    }
}
