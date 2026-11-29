using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Documents;
using ImpiFact.Domain.Platform;
using ImpiFact.Infrastructure.Persistence.Seeding;
using ImpiFact.Integration.Tests.Companies;
using ImpiFact.Integration.Tests.Model;
using Microsoft.EntityFrameworkCore;

namespace ImpiFact.Integration.Tests.Platform;

/// <summary>
/// <c>GET /api/v1/platform/monitoring</c> (phase 7b, T2, S3.2) on its own database, so every number is known: the DIAN
/// status from the saved calls of the last hour, the queue counts, the recent errors of the outbox and of the rejected or
/// failed documents with the company name and NIT, newest first and at most 20, and platform-only access.
/// </summary>
[TestFixture]
[Category("Integration")]
public sealed class PlatformMonitoringApiTests
{
    private TestDatabaseServer? _container;
    private CompanyApiFactory? _api;
    private DateTimeOffset _now;
    private Guid _alfa;
    private Guid _beta;
    private string _alfaNit = "";
    private string _betaNit = "";

    private CompanyApiFactory Api => _api ?? throw new InvalidOperationException("The monitoring API host is not running.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        _container = TestDatabase.CreateServer();
        await _container.StartAsync();
        _api = new CompanyApiFactory(_container.GetConnectionString());
        await using (var scope = _api.OpenScope(companyId: null, userId: null, ActorType.System))
        {
            await scope.Db.Database.MigrateAsync();
            await new CatalogSynchronizer(scope.Db).SynchronizeAsync(CancellationToken.None);
        }

        await SeedAsync();
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    [Test]
    public async Task The_dian_block_counts_the_finished_calls_of_the_last_hour_of_every_company()
    {
        var body = await MonitoringAsync();

        var dian = body.GetProperty("dian");
        Assert.Multiple(() =>
        {
            Assert.That(Instant(body.GetProperty("generated_at")), Is.EqualTo(_now));
            Assert.That(dian.GetProperty("window_minutes").GetInt32(), Is.EqualTo(60));
            Assert.That(dian.GetProperty("calls").GetInt32(), Is.EqualTo(5),
                "An answer, a SOAP Fault and three failures in the hour; the old call and the unfinished one do not count.");
            Assert.That(dian.GetProperty("communication_failures").GetInt32(), Is.EqualTo(3),
                "No HTTP answer twice and a 503 without a DIAN answer.");
            Assert.That(dian.GetProperty("status").GetString(), Is.EqualTo("degraded"), "Most of the calls failed.");
            Assert.That(Instant(dian.GetProperty("last_answer_at")), Is.EqualTo(_now.AddMinutes(-40)),
                "A SOAP Fault is an answer of the DIAN.");
            Assert.That(Instant(dian.GetProperty("last_failure_at")), Is.EqualTo(_now.AddMinutes(-10)));
        });
    }

    [Test]
    public async Task The_queue_block_counts_the_outbox_by_state_and_the_documents_and_batches_waiting_for_the_dian()
    {
        var queue = (await MonitoringAsync()).GetProperty("queue");

        var outbox = queue.GetProperty("outbox");
        Assert.Multiple(() =>
        {
            Assert.That(outbox.GetProperty("pending").GetInt32(), Is.EqualTo(7), "Six retrying with an error and one without.");
            Assert.That(outbox.GetProperty("processing").GetInt32(), Is.EqualTo(1));
            Assert.That(outbox.GetProperty("done").GetInt32(), Is.EqualTo(2));
            Assert.That(outbox.GetProperty("failed").GetInt32(), Is.EqualTo(6));
            Assert.That(Instant(outbox.GetProperty("oldest_pending_at")), Is.EqualTo(_now.AddHours(-3)));
            Assert.That(outbox.GetProperty("oldest_pending_age_seconds").GetInt64(), Is.EqualTo(3 * 3600));
            Assert.That(queue.GetProperty("documents").GetProperty("sent").GetInt32(), Is.EqualTo(2));
            Assert.That(queue.GetProperty("documents").GetProperty("unconfirmed").GetInt32(), Is.EqualTo(1));
            Assert.That(queue.GetProperty("batches").GetProperty("queued").GetInt32(), Is.EqualTo(1));
            Assert.That(queue.GetProperty("batches").GetProperty("sent").GetInt32(), Is.EqualTo(2));
        });
    }

    [Test]
    public async Task The_recent_errors_are_the_twenty_newest_of_both_sources_newest_first()
    {
        var errors = (await MonitoringAsync()).GetProperty("recent_errors").EnumerateArray().ToList();

        var times = errors.Select(error => Instant(error.GetProperty("occurred_at"))).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(errors, Has.Count.EqualTo(20), "24 errors are saved; only the 20 newest come back.");
            Assert.That(times, Is.Ordered.Descending);
            Assert.That(times[0], Is.EqualTo(ErrorTime(23)));
            Assert.That(times[^1], Is.EqualTo(ErrorTime(4)), "The four oldest are left out.");
            Assert.That(errors.Select(error => error.GetProperty("source").GetString()).Distinct(), Is.EquivalentTo(new[] { "outbox", "document" }));
            Assert.That(errors.Select(error => error.GetProperty("message").GetString()), Has.None.EqualTo("solved by a retry"),
                "A done message with an old error is not a current error.");
        });
    }

    [Test]
    public async Task A_document_error_names_the_company_the_document_and_why()
    {
        var errors = (await MonitoringAsync()).GetProperty("recent_errors").EnumerateArray().ToList();

        var rejected = errors.Single(error => Instant(error.GetProperty("occurred_at")) == ErrorTime(22));
        var failed = errors.Single(error => Instant(error.GetProperty("occurred_at")) == ErrorTime(20));
        Assert.Multiple(() =>
        {
            Assert.That(rejected.GetProperty("source").GetString(), Is.EqualTo("document"));
            Assert.That(rejected.GetProperty("type").GetString(), Is.EqualTo("rejected"));
            Assert.That(rejected.GetProperty("company_id").GetGuid(), Is.EqualTo(_alfa));
            Assert.That(rejected.GetProperty("company_name").GetString(), Is.EqualTo("Company " + _alfaNit));
            Assert.That(rejected.GetProperty("company_nit").GetString(), Is.EqualTo(_alfaNit));
            Assert.That(rejected.GetProperty("document_number").GetString(), Is.EqualTo("SETP" + DocumentNumber(22)));
            Assert.That(rejected.GetProperty("message").GetString(), Is.EqualTo("Regla: FAU14, Rechazo: error 22"));
            Assert.That(rejected.GetProperty("id").GetGuid(), Is.Not.EqualTo(Guid.Empty));
            Assert.That(failed.GetProperty("type").GetString(), Is.EqualTo("failed"));
            Assert.That(failed.GetProperty("company_nit").GetString(), Is.EqualTo(_betaNit));
        });
    }

    [Test]
    public async Task An_outbox_error_names_its_type_and_company_and_a_system_message_has_no_company()
    {
        var errors = (await MonitoringAsync()).GetProperty("recent_errors").EnumerateArray().ToList();

        var retrying = errors.Single(error => Instant(error.GetProperty("occurred_at")) == ErrorTime(23));
        var system = errors.Single(error => Instant(error.GetProperty("occurred_at")) == ErrorTime(21));
        Assert.Multiple(() =>
        {
            Assert.That(retrying.GetProperty("source").GetString(), Is.EqualTo("outbox"));
            Assert.That(retrying.GetProperty("type").GetString(), Is.EqualTo("SendDocumentToDian"));
            Assert.That(retrying.GetProperty("message").GetString(), Is.EqualTo("DianNotDeliveredException: error 23"));
            Assert.That(retrying.GetProperty("company_name").GetString(), Is.EqualTo("Company " + _alfaNit));
            Assert.That(retrying.GetProperty("company_nit").GetString(), Is.EqualTo(_alfaNit));
            Assert.That(retrying.GetProperty("document_number").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(system.GetProperty("company_id").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(system.GetProperty("company_name").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(system.GetProperty("company_nit").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });
    }

    [Test]
    public async Task Only_the_platform_reads_the_monitoring()
    {
        using var company = await Api.ClientWithNewKeyAsync(_alfa, ApiScopes.DocumentsRead, ApiScopes.ConfigWrite);
        using var companyWithPlatformScope = await Api.ClientWithNewKeyAsync(_alfa, ApiScopes.Platform);
        using var anonymous = Api.CreateClient();

        using var forbidden = await company.GetAsync("/api/v1/platform/monitoring");
        using var stillForbidden = await companyWithPlatformScope.GetAsync("/api/v1/platform/monitoring");
        using var unauthorized = await anonymous.GetAsync("/api/v1/platform/monitoring");

        Assert.Multiple(() =>
        {
            Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(stillForbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "A company credential never reads every company.");
            Assert.That(unauthorized.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    /// <summary>Hora del error número <paramref name="index"/> (0 el más viejo, 23 el más nuevo): uno por minuto.</summary>
    private DateTimeOffset ErrorTime(int index) => _now.AddMinutes(-30 + index);

    private static long DocumentNumber(int index) => 990000100 + index;

    private async Task<JsonElement> MonitoringAsync()
    {
        using var platform = await Api.ClientWithNewKeyAsync(null, ApiScopes.Platform);
        using var response = await platform.GetAsync("/api/v1/platform/monitoring");
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static DateTimeOffset Instant(JsonElement value) =>
        DateTimeOffset.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    /// <summary>
    /// Dos empresas con documentos, lotes, mensajes del outbox y llamadas a la DIAN de cada caso. Los documentos se guardan
    /// uno por uno con el reloj de la API en su hora, porque su <c>updated_at</c> lo pone el contexto al guardar.
    /// </summary>
    private async Task SeedAsync()
    {
        var start = Api.Clock.UtcNow;
        // El reloj solo avanza: todo lo de antes de «ahora» se guarda con horas explícitas o con el reloj en esa hora.
        _now = start.AddHours(1);
        (_alfa, _alfaNit) = (Guid.CreateVersion7(), Nit(1));
        (_beta, _betaNit) = (Guid.CreateVersion7(), Nit(2));
        await using (var scope = Api.OpenScope(null, null, ActorType.System))
        {
            scope.Db.AddRange(ModelGraph.NewCompany(_alfa, _alfaNit), ModelGraph.NewCompany(_beta, _betaNit));
            await scope.Db.SaveChangesAsync();
        }

        // Cola: dos enviados, uno sin confirmar y uno aceptado (que no cuenta); lotes en cola, enviados, abierto y completo.
        var alfaSent = NewDocument(_alfa, 990000001, DocumentStatus.Sent, null);
        var betaSent = NewDocument(_beta, 990000002, DocumentStatus.Sent, null);
        await SaveAsync(
            alfaSent,
            betaSent,
            NewDocument(_alfa, 990000003, DocumentStatus.Unconfirmed, null),
            NewDocument(_alfa, 990000004, DocumentStatus.Accepted, null),
            NewBatch(_alfa, "q1", DocumentBatchStatus.Queued),
            NewBatch(_alfa, "s1", DocumentBatchStatus.Sent),
            NewBatch(_beta, "s2", DocumentBatchStatus.Sent),
            NewBatch(_beta, "o1", DocumentBatchStatus.Open),
            NewBatch(_beta, "c1", DocumentBatchStatus.Completed));

        // Errores 0 a 23, uno por minuto, desde ahora - 30 min: los pares son documentos rechazados (múltiplos de 4) o
        // fallidos, de las dos empresas; los impares, mensajes del outbox que siguen reintentando o que quedaron fallidos.
        var outbox = new List<OutboxMessage>();
        for (var index = 0; index < 24; index++)
        {
            var at = ErrorTime(index);
            if (index % 2 == 0)
            {
                Api.Clock.Advance(at - Api.Clock.UtcNow);
                var rejected = index % 4 == 2;
                var document = NewDocument(
                    rejected ? _alfa : _beta, DocumentNumber(index), rejected ? DocumentStatus.Rejected : DocumentStatus.Failed,
                    rejected ? $"Regla: FAU14, Rechazo: error {index}" : $"Lote no autorizado: error {index}");
                await SaveAsync(document);
            }
            else if (index % 4 == 3)
            {
                outbox.Add(Message(_alfa, OutboxStatus.Pending, $"DianNotDeliveredException: error {index}", createdAt: at, processedAt: null));
            }
            else
            {
                outbox.Add(Message(index == 21 ? null : _beta, OutboxStatus.Failed, $"SmtpException: error {index}", createdAt: at.AddMinutes(-5), processedAt: at));
            }
        }

        // Sin error, en proceso, hechos (uno con un error viejo que un reintento resolvió, y es el más nuevo de todos).
        outbox.Add(Message(_alfa, OutboxStatus.Pending, null, createdAt: _now.AddHours(-3), processedAt: null));
        outbox.Add(Message(_alfa, OutboxStatus.Processing, null, createdAt: _now.AddMinutes(-1), processedAt: null));
        outbox.Add(Message(_beta, OutboxStatus.Done, null, createdAt: _now.AddMinutes(-2), processedAt: _now.AddMinutes(-1)));
        outbox.Add(Message(_beta, OutboxStatus.Done, "solved by a retry", createdAt: _now.AddMinutes(-2), processedAt: _now));

        // Llamadas a la DIAN: en la última hora una respuesta, un SOAP Fault y tres fallas; una de hace dos horas y una
        // sin terminar no cuentan.
        var calls = new[]
        {
            Call(alfaSent, 1, _now.AddMinutes(-50), 200, "Procesado Correctamente."),
            Call(betaSent, 1, _now.AddMinutes(-40), 500, "Fault: el certificado no es válido."),
            Call(alfaSent, 2, _now.AddMinutes(-30), null, null),
            Call(alfaSent, 3, _now.AddMinutes(-20), 503, null),
            Call(betaSent, 2, _now.AddMinutes(-10), null, null),
            Call(alfaSent, 4, _now.AddHours(-2), null, null),
            Call(alfaSent, 5, null, null, null),
        };

        Api.Clock.Advance(_now - Api.Clock.UtcNow);
        await SaveAsync([.. outbox, .. calls]);
    }

    private async Task SaveAsync(params object[] rows)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        scope.Db.AddRange(rows);
        await scope.Db.SaveChangesAsync();
    }

    private static string Nit(int index) =>
        (800000000 + (index * 1111) + Random.Shared.Next(1, 1000)).ToString(CultureInfo.InvariantCulture);

    private static Document NewDocument(Guid companyId, long number, DocumentStatus status, string? description)
    {
        var template = ModelGraph.NewDocument(companyId, number, cufe: null);
        return new Document
        {
            Id = template.Id,
            CompanyId = companyId,
            DocumentTypeId = template.DocumentTypeId,
            TypeEnvironmentId = template.TypeEnvironmentId,
            Prefix = template.Prefix,
            Number = number,
            FullNumber = template.FullNumber,
            Status = status,
            IssueDate = template.IssueDate,
            IssueTime = template.IssueTime,
            IssuedAt = template.IssuedAt,
            CustomerSnapshot = template.CustomerSnapshot,
            CurrencyId = template.CurrencyId,
            LineExtensionAmount = template.LineExtensionAmount,
            TaxExclusiveAmount = template.TaxExclusiveAmount,
            TaxInclusiveAmount = template.TaxInclusiveAmount,
            PayableAmount = template.PayableAmount,
            CreatedByType = ActorKind.ApiKey,
            DianStatusDescription = description,
        };
    }

    private static DocumentBatch NewBatch(Guid companyId, string name, DocumentBatchStatus status) =>
        new() { Id = Guid.CreateVersion7(), CompanyId = companyId, Name = name, Status = status };

    private static OutboxMessage Message(Guid? companyId, OutboxStatus status, string? error, DateTimeOffset createdAt, DateTimeOffset? processedAt) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            CompanyId = companyId,
            Type = error?.StartsWith("Dian", StringComparison.Ordinal) == true ? "SendDocumentToDian" : "SendEmail",
            Payload = new JsonObject { ["document_id"] = Guid.NewGuid() },
            Status = status,
            Attempts = 1,
            NextAttemptAt = createdAt,
            LastError = error,
            CreatedAt = createdAt,
            ProcessedAt = processedAt,
        };

    /// <summary>Una llamada a la DIAN del documento; sin <paramref name="finishedAt"/> sigue en curso desde hace 5 minutos.</summary>
    private DianSubmission Call(Document document, int attempt, DateTimeOffset? finishedAt, int? httpStatus, string? description) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            CompanyId = document.CompanyId,
            DocumentId = document.Id,
            Attempt = attempt,
            Operation = DianOperation.SendBillSync,
            TypeEnvironmentId = document.TypeEnvironmentId,
            StartedAt = (finishedAt ?? _now.AddMinutes(-5)).AddSeconds(-2),
            FinishedAt = finishedAt,
            HttpStatus = httpStatus,
            DianStatusDescription = description,
        };
}
