using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Platform;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Application.Features.Platform.AuditLogs;
using ImpiFact.Application.Tests.Features.Companies;
using ImpiFact.Domain.Common;

namespace ImpiFact.Application.Tests.Features.Platform.AuditLogs;

/// <summary>
/// The platform audit viewer (phase 7b, T3, S3.3): the query validation, the paging by id, the Colombian calendar of the
/// date range, the platform-only guard and the masking of the changes. The SQL itself is covered by the integration
/// tests on the three engines.
/// </summary>
public sealed class ListPlatformAuditLogsTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 10, 0, 0, TimeSpan.Zero);

    private FakeAuditLogReads _reads = null!;

    [SetUp]
    public void SetUp() => _reads = new FakeAuditLogReads();

    [Test]
    public void An_empty_query_is_valid() =>
        Assert.That(Validate(new ListPlatformAuditLogsQuery()).IsValid, Is.True);

    [TestCase(0, "El campo limit debe ser como mínimo 1.")]
    [TestCase(101, "El campo limit debe ser como máximo 100.")]
    public void The_limit_goes_from_1_to_100(int limit, string message) =>
        Assert.That(Errors(new ListPlatformAuditLogsQuery { Limit = limit }), Is.EqualTo(new[] { ("limit", message) }));

    [TestCase("no-es-un-cursor")]
    [TestCase("MA")]
    [TestCase("LTE")]
    [TestCase("YWJj")]
    public void A_cursor_that_is_not_one_of_ours_is_invalid(string cursor) =>
        Assert.That(Errors(new ListPlatformAuditLogsQuery { Cursor = cursor }), Is.EqualTo(new[] { ("cursor", "cursor es inválido.") }));

    [Test]
    public void From_after_to_is_invalid() =>
        Assert.That(Errors(new ListPlatformAuditLogsQuery { From = "2026-01-11", To = "2026-01-10" }),
            Is.EqualTo(new[] { ("to", "to debe ser una fecha posterior o igual a from.") }));

    [TestCase("2026-13-01")]
    [TestCase("10/01/2026")]
    [TestCase("9999-12-31")]
    public void A_date_that_is_not_yyyy_mm_dd_is_invalid(string date) =>
        Assert.That(Errors(new ListPlatformAuditLogsQuery { From = date, To = date }),
            Is.EqualTo(new[] { ("from", "from no es una fecha válida."), ("to", "to no es una fecha válida.") }));

    [TestCase("anonymous", true)]
    [TestCase("user", true)]
    [TestCase("api_key", true)]
    [TestCase("platform", true)]
    [TestCase("system", true)]
    [TestCase("", true)]
    [TestCase("User", false)]
    [TestCase("robot", false)]
    [TestCase("1", false)]
    public void The_actor_type_is_one_of_the_five_names(string actorType, bool valid) =>
        Assert.That(Errors(new ListPlatformAuditLogsQuery { ActorType = actorType }),
            valid ? Is.Empty : Is.EqualTo(new[] { ("actor_type", "actor_type es inválido.") }));

    [Test]
    public void Over_long_texts_are_invalid() =>
        Assert.That(Errors(new ListPlatformAuditLogsQuery
            {
                Action = new string('a', 101), EntityType = new string('e', 101), CompanyNit = new string('9', 21),
            }),
            Is.EqualTo(new[]
            {
                ("company_nit", "company_nit no debe ser mayor que 20 caracteres."),
                ("action", "action no debe ser mayor que 100 caracteres."),
                ("entity_type", "entity_type no debe ser mayor que 100 caracteres."),
            }));

    [Test]
    public void A_nit_with_letters_or_control_characters_in_the_texts_is_invalid() =>
        Assert.That(Errors(new ListPlatformAuditLogsQuery { CompanyNit = "900-1", Action = "a\0", EntityType = "b\u0001" }),
            Is.EqualTo(new[]
            {
                ("company_nit", "company_nit es inválido."), ("action", "action es inválido."), ("entity_type", "entity_type es inválido."),
            }));

    [Test]
    public async Task The_first_page_asks_one_row_more_than_the_default_limit_with_no_filters()
    {
        await List(new ListPlatformAuditLogsQuery());

        Assert.That(_reads.LastFilter, Is.EqualTo(new PlatformAuditLogFilter(null, null, null, null, null, null, null, 21)));
    }

    [Test]
    public async Task The_filters_reach_the_read_trimmed_and_the_dates_in_the_colombian_calendar()
    {
        await List(new ListPlatformAuditLogsQuery
        {
            CompanyNit = " 900123456 ", Action = " company.updated ", EntityType = " Company ", ActorType = "api_key",
            From = "2026-01-10", To = "2026-01-12", Limit = 5,
        });

        Assert.That(_reads.LastFilter, Is.EqualTo(new PlatformAuditLogFilter(
            "900123456", "company.updated", "Company", ActorKind.ApiKey,
            new DateTimeOffset(2026, 1, 10, 5, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 1, 13, 5, 0, 0, TimeSpan.Zero),
            null, 6)));
    }

    [Test]
    public async Task Blank_filters_do_not_filter()
    {
        await List(new ListPlatformAuditLogsQuery { CompanyNit = " ", Action = "", EntityType = "  ", ActorType = "", From = "", To = "" });

        Assert.That(_reads.LastFilter, Is.EqualTo(new PlatformAuditLogFilter(null, null, null, null, null, null, null, 21)));
    }

    [Test]
    public async Task A_full_page_gives_the_cursor_of_its_last_row_and_the_cursor_brings_the_rows_before_it()
    {
        _reads.Rows.AddRange([Row(30), Row(20), Row(10)]);

        var first = await List(new ListPlatformAuditLogsQuery { Limit = 2 });
        var second = await List(new ListPlatformAuditLogsQuery { Limit = 2, Cursor = first.Value.NextCursor });

        Assert.Multiple(() =>
        {
            Assert.That(first.Value.Items.Select(item => item.Id), Is.EqualTo(new long[] { 30, 20 }));
            Assert.That(first.Value.NextCursor, Is.Not.Null);
            Assert.That(_reads.LastFilter!.BeforeId, Is.EqualTo(20));
            Assert.That(second.Value.Items.Select(item => item.Id), Is.EqualTo(new long[] { 10 }));
            Assert.That(second.Value.NextCursor, Is.Null);
        });
    }

    [Test]
    public async Task An_item_carries_the_log_its_company_and_its_masked_changes()
    {
        var companyId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        _reads.Rows.Add(new PlatformAuditLogRow(
            7, new DateTimeOffset(2026, 1, 14, 20, 0, 0, TimeSpan.Zero), companyId, "ACME S.A.S.", "900123456", "7", ActorKind.User,
            actorId, "certificate.uploaded", "Certificate", "c-1", "corr-1", "10.0.0.1", "Mozilla/5.0",
            """{"PasswordCipher": "abc", "Subject": "CN=ACME"}"""));

        var item = (await List(new ListPlatformAuditLogsQuery())).Value.Items.Single();

        Assert.That(item, Is.EqualTo(new PlatformAuditLogItem
        {
            Id = 7, CreatedAt = new DateTimeOffset(2026, 1, 14, 20, 0, 0, TimeSpan.Zero), CompanyId = companyId,
            CompanyName = "ACME S.A.S.", CompanyNit = "900123456", CompanyDv = "7", ActorType = "user", ActorId = actorId,
            Action = "certificate.uploaded", EntityType = "Certificate", EntityId = "c-1", CorrelationId = "corr-1",
            Ip = "10.0.0.1", UserAgent = "Mozilla/5.0", Changes = item.Changes,
        }));
        Assert.That(item.Changes!.ToJsonString(), Is.EqualTo("""{"PasswordCipher":"***","Subject":"CN=ACME"}"""));
    }

    public static IEnumerable<TestCaseData> NotPlatform()
    {
        yield return new TestCaseData(new FakeTenant { CompanyId = Guid.NewGuid(), Actor = ActorType.ApiKey, Scopes = new HashSet<string> { ApiScopes.Platform } })
            .SetArgDisplayNames("company key");
        yield return new TestCaseData(new FakeTenant { CompanyId = Guid.NewGuid(), UserId = Guid.NewGuid(), Actor = ActorType.User, Scopes = new HashSet<string> { ApiScopes.Platform } })
            .SetArgDisplayNames("user with a company");
        yield return new TestCaseData(new FakeTenant { UserId = Guid.NewGuid(), Actor = ActorType.User })
            .SetArgDisplayNames("user without platform scope");
    }

    [TestCaseSource(nameof(NotPlatform))]
    public async Task Only_the_platform_reads_the_audit_logs(FakeTenant tenant)
    {
        var result = await new ListPlatformAuditLogsHandler(_reads, tenant).HandleAsync(new ListPlatformAuditLogsQuery(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error.Type, Is.EqualTo(ErrorType.Forbidden));
            Assert.That(result.Error.Code, Is.EqualTo("platform.forbidden"));
            Assert.That(_reads.LastFilter, Is.Null);
        });
    }

    private static FluentValidation.Results.ValidationResult Validate(ListPlatformAuditLogsQuery query) =>
        new ListPlatformAuditLogsValidator().Validate(query);

    private static IReadOnlyList<(string, string)> Errors(ListPlatformAuditLogsQuery query) =>
        Validate(query).Errors.Select(error => (error.PropertyName, error.ErrorMessage)).ToList();

    private Task<Result<PlatformAuditLogListResponse>> List(ListPlatformAuditLogsQuery query) =>
        new ListPlatformAuditLogsHandler(_reads, Platform()).HandleAsync(query, CancellationToken.None);

    private static FakeTenant Platform() => new() { Actor = ActorType.Platform, Scopes = new HashSet<string> { ApiScopes.Platform } };

    private static PlatformAuditLogRow Row(long id) =>
        new(id, Now, null, null, null, null, ActorKind.System, null, "a", "e", null, null, null, null, null);

    /// <summary>Holds rows newest first and answers like the SQL: those before the cursor, up to <c>Take</c>.</summary>
    private sealed class FakeAuditLogReads : IPlatformAuditLogReads
    {
        public List<PlatformAuditLogRow> Rows { get; } = [];

        public PlatformAuditLogFilter? LastFilter { get; private set; }

        public Task<IReadOnlyList<PlatformAuditLogRow>> ListAsync(PlatformAuditLogFilter filter, CancellationToken ct)
        {
            LastFilter = filter;
            IReadOnlyList<PlatformAuditLogRow> rows = Rows.Where(row => filter.BeforeId is not { } before || row.Id < before).Take(filter.Take).ToList();
            return Task.FromResult(rows);
        }
    }
}
