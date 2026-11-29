using System.Net.Http.Json;
using System.Text.Json;
using ImpiFact.Integration.Tests.Identity;

namespace ImpiFact.Integration.Tests.OpenApi;

/// <summary>
/// El documento OpenAPI (la descripción estándar de una API HTTP) es el contrato del que se genera el cliente del panel
/// (<c>web/projects/api</c>, con <c>npm run api:generate</c>). Por eso cada operación tiene un <c>operationId</c>
/// legible y estable (el nombre del método en el cliente generado), la respuesta del panel en la sesión está descrita
/// y el documento sale igual en cada generación, para que la verificación de diferencias del CI (integración continua)
/// tenga sentido.
/// </summary>
[TestFixture]
public sealed class OpenApiContractTests
{
    /// <summary>Rutas que solo existen en el host de pruebas (<see cref="TestEndpoints"/>), no en la API real.</summary>
    private const string TestOnlyPrefix = "/test/";

    private static readonly string[] HttpMethods = ["get", "put", "post", "delete", "patch", "head", "options", "trace"];

    private IdentityApiFactory _factory = null!;
    private JsonElement _document;

    [OneTimeSetUp]
    public async Task LoadDocument()
    {
        _factory = new IdentityApiFactory();
        _document = await DocumentOf(_factory);
    }

    [OneTimeTearDown]
    public void StopApi() => _factory.Dispose();

    [Test]
    public void Every_operation_has_a_unique_camel_case_operation_id()
    {
        var operations = Operations().ToList();
        var ids = operations.Select(operation => Text(operation.Operation, "operationId")).ToList();

        Assert.That(operations, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (var (name, operation) in operations)
            {
                Assert.That(Text(operation, "operationId"), Does.Match("^[a-z][a-zA-Z0-9]*$"), $"{name} has no camelCase operationId.");
            }

            Assert.That(ids.GroupBy(id => id).Where(group => group.Count() > 1).Select(group => group.Key), Is.Empty, "Repeated operationIds.");
        });
    }

    /// <summary>
    /// Cada <c>operationId</c> es el nombre de un método del cliente del panel: cambiarlo rompe el código que lo usa. Esta
    /// lista obliga a que un cambio de nombre sea deliberado.
    /// </summary>
    [TestCase("POST /api/v1/auth/login", "login")]
    [TestCase("POST /api/v1/auth/refresh", "refreshSession")]
    [TestCase("POST /api/v1/auth/logout", "logout")]
    [TestCase("POST /api/v1/api-keys", "createApiKey")]
    [TestCase("DELETE /api/v1/api-keys/{id}", "revokeApiKey")]
    [TestCase("GET /api/v1/api-keys", "listApiKeys")]
    [TestCase("POST /api/v1/users", "createUser")]
    [TestCase("GET /api/v1/me/companies", "listMyCompanies")]
    [TestCase("GET /api/v1/companies/{nit}/users", "listCompanyUsers")]
    [TestCase("PATCH /api/v1/companies/{nit}/users/{userId}", "updateCompanyUser")]
    [TestCase("POST /api/v1/auth/password-reset/request", "requestPasswordReset")]
    [TestCase("POST /api/v1/auth/password-reset/confirm", "confirmPasswordReset")]
    [TestCase("POST /api/v1/companies/{nit}/{dv}", "createCompany")]
    [TestCase("PUT /api/v1/companies/{nit}/{dv}", "updateCompany")]
    [TestCase("PUT /api/v1/companies/{nit}/environment", "setCompanyEnvironment")]
    [TestCase("PUT /api/v1/companies/{nit}/software", "setCompanySoftware")]
    [TestCase("PUT /api/v1/companies/{nit}/certificate", "uploadCompanyCertificate")]
    [TestCase("PUT /api/v1/companies/{nit}/resolution", "saveCompanyResolution")]
    [TestCase("GET /api/v1/companies/{nit}/certificates", "listCompanyCertificates")]
    [TestCase("GET /api/v1/companies/{nit}/certificate/end-date", "getCertificateEndDate")]
    [TestCase("GET /api/v1/companies/{nit}/numbering-ranges", "getNumberingRanges")]
    [TestCase("GET /api/v1/companies/{nit}", "getCompany")]
    [TestCase("GET /api/v1/companies/{nit}/environments", "getCompanyEnvironments")]
    [TestCase("GET /api/v1/companies/{nit}/software", "getCompanySoftware")]
    [TestCase("GET /api/v1/companies/{nit}/resolutions", "listCompanyResolutions")]
    [TestCase("PUT /api/v1/companies/{nit}/resolutions/{id}/next-number", "setResolutionNextNumber")]
    [TestCase("GET /api/v1/companies/{nit}/setup-status", "getCompanySetupStatus")]
    [TestCase("GET /api/v1/platform/companies", "listPlatformCompanies")]
    [TestCase("GET /api/v1/platform/companies/alerts", "countPlatformCompanyAlerts")]
    [TestCase("GET /api/v1/platform/companies/export.csv", "exportPlatformCompaniesCsv")]
    [TestCase("GET /api/v1/platform/companies/export.xlsx", "exportPlatformCompaniesXlsx")]
    [TestCase("POST /api/v1/platform/companies/{nit}/deactivate", "deactivatePlatformCompany")]
    [TestCase("GET /api/v1/platform/monitoring", "getPlatformMonitoring")]
    [TestCase("POST /api/v1/platform/companies/{nit}/reactivate", "reactivatePlatformCompany")]
    [TestCase("GET /api/v1/platform/audit-logs", "listPlatformAuditLogs")]
    [TestCase("POST /api/v1/backups", "requestCompanyBackup")]
    [TestCase("GET /api/v1/backups", "listCompanyBackups")]
    [TestCase("GET /api/v1/backups/{id}/download", "downloadCompanyBackup")]
    [TestCase("GET /api/v1/backups/schedule", "getBackupSchedule")]
    [TestCase("PUT /api/v1/backups/schedule", "setBackupSchedule")]
    [TestCase("POST /api/v1/platform/companies/{nit}/backups", "requestPlatformCompanyBackup")]
    [TestCase("GET /api/v1/platform/companies/{nit}/backups", "listPlatformCompanyBackups")]
    [TestCase("GET /api/v1/platform/companies/{nit}/backups/{id}/download", "downloadPlatformCompanyBackup")]
    [TestCase("PUT /api/v1/companies/{nit}/plan", "assignCompanyPlan")]
    [TestCase("PUT /api/v1/companies/{nit}/logo", "saveCompanyLogo")]
    [TestCase("GET /api/v1/companies/{nit}/logo", "getCompanyLogo")]
    [TestCase("DELETE /api/v1/companies/{nit}/logo", "deleteCompanyLogo")]
    [TestCase("GET /api/v1/companies/{nit}/mail-settings", "getCompanyMailSettings")]
    [TestCase("PUT /api/v1/companies/{nit}/mail-settings", "saveCompanyMailSettings")]
    [TestCase("DELETE /api/v1/companies/{nit}/mail-settings", "deleteCompanyMailSettings")]
    [TestCase("GET /api/v1/information/{nit}", "listValidatedDocuments")]
    [TestCase("GET /api/v1/information/{nit}/{desde}", "listValidatedDocumentsOfDay")]
    [TestCase("GET /api/v1/information/{nit}/{desde}/{hasta}", "listValidatedDocumentsBetween")]
    [TestCase("GET /api/v1/information/{nit}/page/{page}/page", "listValidatedDocumentsPage")]
    [TestCase("GET /api/v1/total_documents/{nit}", "countValidatedDocuments")]
    [TestCase("GET /api/v1/total_documents/{nit}/{desde}", "countValidatedDocumentsOfDay")]
    [TestCase("GET /api/v1/total_documents/{nit}/{desde}/{hasta}", "countValidatedDocumentsBetween")]
    [TestCase("GET /api/v1/documents/current-number/{type}", "getNextDocumentNumber")]
    [TestCase("GET /api/v1/documents", "listDocuments")]
    [TestCase("GET /api/v1/documents/export.csv", "exportDocumentsCsv")]
    [TestCase("GET /api/v1/documents/export.xlsx", "exportDocumentsXlsx")]
    [TestCase("GET /api/v1/documents/export.pdf", "exportDocumentsPdf")]
    [TestCase("GET /api/v1/documents/{id}", "getDocument")]
    [TestCase("GET /api/v1/documents/by-cufe/{cufe}", "getDocumentByCufe")]
    [TestCase("POST /api/v1/documents/invoices", "issueInvoice")]
    [TestCase("POST /api/v1/documents/invoices/preview", "previewInvoice")]
    [TestCase("POST /api/v1/documents/invoices/test-set/{testSetId}", "issueTestSetInvoice")]
    [TestCase("POST /api/v1/documents/invoices/aiu", "issueAiuInvoice")]
    [TestCase("POST /api/v1/documents/invoices/aiu/test-set/{testSetId}", "issueTestSetAiuInvoice")]
    [TestCase("POST /api/v1/documents/invoices/mandate", "issueMandateInvoice")]
    [TestCase("POST /api/v1/documents/invoices/mandate/test-set/{testSetId}", "issueTestSetMandateInvoice")]
    [TestCase("POST /api/v1/documents/invoices/transport", "issueTransportInvoice")]
    [TestCase("POST /api/v1/documents/invoices/transport/test-set/{testSetId}", "issueTestSetTransportInvoice")]
    [TestCase("POST /api/v1/documents/invoices/export", "issueExportInvoice")]
    [TestCase("POST /api/v1/documents/invoices/export/test-set/{testSetId}", "issueTestSetExportInvoice")]
    [TestCase("POST /api/v1/documents/invoices/contingency", "issueContingencyInvoice")]
    [TestCase("POST /api/v1/documents/invoices/contingency/test-set/{testSetId}", "issueTestSetContingencyInvoice")]
    [TestCase("POST /api/v1/documents/invoices/dian-contingency", "issueDianContingencyInvoice")]
    [TestCase("POST /api/v1/documents/invoices/dian-contingency/send-pending", "sendPendingContingencyInvoices")]
    [TestCase("GET /api/v1/documents/batches", "listDocumentBatches")]
    [TestCase("POST /api/v1/documents/batches", "createDocumentBatch")]
    [TestCase("GET /api/v1/documents/batches/{id}", "getDocumentBatch")]
    [TestCase("POST /api/v1/documents/batches/{id}/documents/{type}", "addDocumentToBatch")]
    [TestCase("POST /api/v1/documents/batches/{id}/send", "sendDocumentBatch")]
    [TestCase("POST /api/v1/documents/support-documents", "issueSupportDocument")]
    [TestCase("POST /api/v1/documents/support-documents/test-set/{testSetId}", "issueTestSetSupportDocument")]
    [TestCase("POST /api/v1/documents/support-documents/adjustment-notes", "issueSupportDocumentAdjustmentNote")]
    [TestCase("POST /api/v1/documents/support-documents/adjustment-notes/test-set/{testSetId}", "issueTestSetSupportDocumentAdjustmentNote")]
    [TestCase("POST /api/v1/documents/credit-notes", "issueCreditNote")]
    [TestCase("POST /api/v1/documents/credit-notes/preview", "previewCreditNote")]
    [TestCase("POST /api/v1/documents/credit-notes/test-set/{testSetId}", "issueTestSetCreditNote")]
    [TestCase("POST /api/v1/documents/debit-notes", "issueDebitNote")]
    [TestCase("POST /api/v1/documents/debit-notes/preview", "previewDebitNote")]
    [TestCase("POST /api/v1/documents/debit-notes/test-set/{testSetId}", "issueTestSetDebitNote")]
    [TestCase("POST /api/v1/documents/calculate", "calculateDocumentTotals")]
    [TestCase("GET /api/v1/documents/by-cufe/{trackId}/dian-status", "getDocumentDianStatus")]
    [TestCase("GET /api/v1/documents/by-cufe/{trackId}/xml", "getDocumentXml")]
    [TestCase("GET /api/v1/documents/zip/{trackId}/dian-status", "getTestSetZipStatus")]
    [TestCase("GET /api/v1/documents/{id}/files/{kind}", "downloadDocumentFile")]
    [TestCase("POST /api/v1/documents/pdf/merge", "mergeDocumentPdfs")]
    [TestCase("POST /api/v1/documents/{id}/pdf/regenerate", "regenerateDocumentPdf")]
    [TestCase("POST /api/v1/documents/{id}/attached-document/regenerate", "regenerateAttachedDocument")]
    [TestCase("POST /api/v1/documents/{id}/email", "resendDocumentEmail")]
    [TestCase("GET /api/v1/plans", "listPlans")]
    [TestCase("GET /api/v1/plans/{id}", "getPlan")]
    [TestCase("PUT /api/v1/plans/{id}", "savePlan")]
    [TestCase("POST /api/v1/plans", "createPlan")]
    [TestCase("GET /api/v1/plans/{id}/companies", "listPlanCompanies")]
    [TestCase("GET /api/v1/plans/current", "getCurrentPlan")]
    [TestCase("GET /api/v1/notifications", "listNotifications")]
    [TestCase("POST /api/v1/notifications/{id}/read", "markNotificationRead")]
    [TestCase("POST /api/v1/notifications/read-all", "markAllNotificationsRead")]
    [TestCase("GET /api/v1/customers", "listCustomers")]
    [TestCase("GET /api/v1/customers/lookup", "lookupAcquirer")]
    [TestCase("GET /api/v1/customers/{id}", "getCustomer")]
    [TestCase("POST /api/v1/customers", "createCustomer")]
    [TestCase("PUT /api/v1/customers/{id}", "updateCustomer")]
    [TestCase("POST /api/v1/customers/{id}/deactivate", "deactivateCustomer")]
    [TestCase("GET /api/v1/products", "listProducts")]
    [TestCase("GET /api/v1/products/{id}", "getProduct")]
    [TestCase("POST /api/v1/products", "createProduct")]
    [TestCase("PUT /api/v1/products/{id}", "updateProduct")]
    [TestCase("POST /api/v1/products/{id}/deactivate", "deactivateProduct")]
    [TestCase("GET /api/v1/dashboard/summary", "getDashboardSummary")]
    [TestCase("GET /api/v1/catalogs/{name}", "listCatalog")]
    [TestCase("GET /api/v1/received-documents", "listReceivedDocuments")]
    [TestCase("POST /api/v1/received-documents", "loadReceivedDocument")]
    [TestCase("GET /api/v1/received-documents/{id}", "getReceivedDocument")]
    [TestCase("GET /api/v1/received-documents/{id}/xml", "downloadReceivedDocumentXml")]
    [TestCase("GET /api/v1/received-documents/{id}/dian-events", "getReceivedDocumentDianEvents")]
    [TestCase("POST /api/v1/received-documents/{id}/events", "sendReceivedDocumentEvent")]
    [TestCase("GET /api/v1/documents/{id}/events", "listDocumentEvents")]
    [TestCase("POST /api/v1/documents/{id}/events", "sendDocumentEvent")]
    [TestCase("GET /api/v1/documents/{id}/dian-events", "getDocumentDianEvents")]
    public void An_operation_keeps_its_pinned_operation_id(string name, string operationId)
    {
        var operation = Operations().Where(candidate => candidate.Name == name).Select(candidate => candidate.Operation).ToList();

        Assert.That(operation, Has.Count.EqualTo(1), $"{name} is not documented.");
        Assert.That(Text(operation[0], "operationId"), Is.EqualTo(operationId));
    }

    /// <summary>
    /// Con <c>X-Client: panel</c> el cuerpo no trae <c>refresh_token</c> (va en la cookie). La respuesta 200 describe
    /// las dos formas, cada una con nombre propio, para que el cliente generado tipifique bien la del panel.
    /// </summary>
    [TestCase("POST /api/v1/auth/login")]
    [TestCase("POST /api/v1/auth/refresh")]
    public void The_session_operations_describe_the_integration_and_the_panel_responses(string name)
    {
        var operation = Operations().Single(candidate => candidate.Name == name).Operation;
        var schema = operation.GetProperty("responses").GetProperty("200").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema");
        var references = schema.TryGetProperty("oneOf", out var oneOf)
            ? oneOf.EnumerateArray().Select(option => Text(option, "$ref")).ToList()
            : [];

        Assert.That(references, Is.EqualTo(new[] { "#/components/schemas/SessionTokens", "#/components/schemas/PanelSessionTokens" }));
    }

    [Test]
    public void The_panel_session_schema_has_no_refresh_token_and_the_integration_one_requires_it()
    {
        var schemas = _document.GetProperty("components").GetProperty("schemas");
        var panel = schemas.GetProperty("PanelSessionTokens");
        var integration = schemas.GetProperty("SessionTokens");

        Assert.Multiple(() =>
        {
            Assert.That(panel.GetProperty("properties").TryGetProperty("refresh_token", out _), Is.False);
            Assert.That(Names(panel, "required"), Is.EquivalentTo(new[]
            {
                "access_token", "expires_at", "refresh_token_expires_at", "company_id", "roles", "companies", "email",
            }));
            Assert.That(Names(integration, "required"), Does.Contain("email"));
            Assert.That(Text(panel, "description"), Does.Contain("X-Client: panel"));
            Assert.That(Names(integration, "required"), Does.Contain("refresh_token"));
            Assert.That(Text(integration, "description"), Does.Contain("X-Client: panel"));
        });
    }

    // Phase 7a, T7: health_fields is an optional, additive member of the invoice body (php-rules 17).
    // Phase 7b, T2: the monitoring is a new operation with its own schema; the panel reads these three blocks.
    [Test]
    public void The_platform_monitoring_describes_the_dian_status_the_queue_and_the_recent_errors()
    {
        var operation = _document.GetProperty("paths").GetProperty("/api/v1/platform/monitoring").GetProperty("get");
        var schemas = _document.GetProperty("components").GetProperty("schemas");
        var response = operation.GetProperty("responses").GetProperty("200").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema");

        Assert.Multiple(() =>
        {
            Assert.That(Text(response, "$ref"), Is.EqualTo("#/components/schemas/PlatformMonitoringResponse"));
            Assert.That(Text(operation, "summary"), Is.EqualTo("Ver el monitoreo de la plataforma"));
            Assert.That(schemas.GetProperty("PlatformMonitoringResponse").GetProperty("properties").EnumerateObject().Select(property => property.Name),
                Is.EquivalentTo(new[] { "generated_at", "dian", "queue", "recent_errors" }));
            Assert.That(schemas.GetProperty("PlatformRecentError").GetProperty("properties").EnumerateObject().Select(property => property.Name),
                Is.SupersetOf(new[] { "source", "occurred_at", "company_name", "company_nit", "type", "message" }));
        });
    }

    [TestCase("/api/v1/documents/invoices")]
    [TestCase("/api/v1/documents/invoices/test-set/{testSetId}")]
    public void The_invoice_body_accepts_optional_health_fields(string path)
    {
        var schema = _document.GetProperty("paths").GetProperty(path).GetProperty("post").GetProperty("requestBody")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema");

        var health = schema.GetProperty("properties").GetProperty("health_fields");

        var required = schema.TryGetProperty("required", out var names) ? names.EnumerateArray().Select(name => name.GetString()).ToList() : [];
        Assert.That(required, Does.Not.Contain("health_fields"));
        Assert.That(health.GetRawText(), Does.Contain("users_info").And.Contain("health_type_operation_id"));
    }

    // End-of-7a verification (minor): the notes and the invoice variants share the body, accept health_fields and drop it
    // without a word. Behavior stays (no 422); the contract says it.
    private const string HealthOnlyInInvoice =
        "Solo la factura nacional de venta (y su ruta de set de pruebas) usa health_fields; las demás rutas lo ignoran.";

    [TestCase("/api/v1/documents/credit-notes")]
    [TestCase("/api/v1/documents/debit-notes/test-set/{testSetId}")]
    [TestCase("/api/v1/documents/invoices/aiu")]
    [TestCase("/api/v1/documents/invoices/mandate")]
    [TestCase("/api/v1/documents/invoices/export")]
    [TestCase("/api/v1/documents/invoices/transport")]
    [TestCase("/api/v1/documents/invoices/contingency")]
    [TestCase("/api/v1/documents/invoices/dian-contingency")]
    [TestCase("/api/v1/documents/support-documents")]
    [TestCase("/api/v1/documents/credit-notes/preview")]
    public void A_route_that_ignores_health_fields_says_so(string path)
    {
        var operation = _document.GetProperty("paths").GetProperty(path).GetProperty("post");
        var health = operation.GetProperty("requestBody").GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("properties").GetProperty("health_fields");

        Assert.Multiple(() =>
        {
            Assert.That(operation.GetProperty("description").GetString(), Does.Contain(HealthOnlyInInvoice));
            Assert.That(health.GetProperty("description").GetString(), Is.EqualTo(HealthOnlyInInvoice));
        });
    }

    // Phase 7b, T1a: the company alerts are additive: an optional query parameter and a new array in each item.
    [Test]
    public void The_platform_company_list_takes_an_optional_alert_and_returns_the_alerts_of_each_company()
    {
        var operation = _document.GetProperty("paths").GetProperty("/api/v1/platform/companies").GetProperty("get");
        var alert = operation.GetProperty("parameters").EnumerateArray().Single(parameter => Text(parameter, "name") == "alert");
        var item = _document.GetProperty("components").GetProperty("schemas").GetProperty("PlatformCompanyItem");

        Assert.Multiple(() =>
        {
            Assert.That(Text(alert, "in"), Is.EqualTo("query"));
            Assert.That(alert.TryGetProperty("required", out var required) && required.GetBoolean(), Is.False);
            Assert.That(item.GetProperty("properties").GetProperty("alerts").GetRawText(), Does.Contain("array"));
            Assert.That(Names(item, "required"), Does.Not.Contain("alerts"));
        });
    }

    // Phase 7b, T4: packages by family are additive: two optional request fields and two new response members.
    [TestCase("/api/v1/plans", "post")]
    [TestCase("/api/v1/plans/{id}", "put")]
    public void The_plan_body_takes_optional_families_and_a_health_quota(string path, string method)
    {
        var schema = _document.GetProperty("paths").GetProperty(path).GetProperty(method).GetProperty("requestBody")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema");
        if (schema.TryGetProperty("$ref", out var reference))
        {
            schema = _document.GetProperty("components").GetProperty("schemas").GetProperty(reference.GetString()!.Split('/')[^1]);
        }

        Assert.Multiple(() =>
        {
            Assert.That(schema.GetProperty("properties").GetProperty("families").GetRawText(), Does.Contain("array"));
            Assert.That(schema.GetProperty("properties").TryGetProperty("qty_docs_health", out _), Is.True);
            Assert.That(Names(schema, "required"), Does.Not.Contain("families").And.Not.Contain("qty_docs_health"));
        });
    }

    [TestCase("PlanResponse", "families")]
    [TestCase("PlanResponse", "qty_docs_health")]
    [TestCase("DashboardPlanResponse", "families")]
    public void The_plan_responses_list_the_families(string schemaName, string property)
    {
        var schema = _document.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);

        Assert.That(schema.GetProperty("properties").TryGetProperty(property, out _), Is.True);
    }

    // Phase 7b, T3: the platform audit viewer is a new read with optional filters only.
    [Test]
    public void The_platform_audit_log_list_takes_only_optional_filters_and_documents_its_items()
    {
        var operation = _document.GetProperty("paths").GetProperty("/api/v1/platform/audit-logs").GetProperty("get");
        var parameters = operation.GetProperty("parameters").EnumerateArray().ToList();
        var item = _document.GetProperty("components").GetProperty("schemas").GetProperty("PlatformAuditLogItem");

        Assert.Multiple(() =>
        {
            Assert.That(parameters.Select(parameter => Text(parameter, "name")), Is.EquivalentTo(new[]
            {
                "company_nit", "action", "entity_type", "actor_type", "from", "to", "cursor", "limit",
            }));
            Assert.That(parameters.Where(parameter => parameter.TryGetProperty("required", out var required) && required.GetBoolean()), Is.Empty);
            Assert.That(parameters.Select(parameter => Text(parameter, "in")).Distinct(), Is.EqualTo(new[] { "query" }));
            Assert.That(Text(operation, "summary"), Is.Not.Empty);
            Assert.That(Text(operation, "description"), Does.Contain("***").And.Contain("platform:*"));
            Assert.That(item.GetProperty("properties").EnumerateObject().Select(property => property.Name), Is.SupersetOf(new[]
            {
                "id", "created_at", "company_id", "company_name", "company_nit", "actor_type", "actor_id", "action", "entity_type",
                "entity_id", "correlation_id", "ip", "user_agent", "changes",
            }));
        });
    }

    // Phase 7b, T6: invoices:write is additive; the routes of the invoice family say they take either scope, and the
    // support document family and RADIAN keep documents:write only.
    [TestCase("/api/v1/documents/invoices", "post")]
    [TestCase("/api/v1/documents/invoices/aiu", "post")]
    [TestCase("/api/v1/documents/credit-notes", "post")]
    [TestCase("/api/v1/documents/calculate", "post")]
    [TestCase("/api/v1/documents/batches", "post")]
    [TestCase("/api/v1/customers", "post")]
    public void An_invoice_family_route_takes_documents_write_or_invoices_write(string path, string method) =>
        Assert.That(Text(_document.GetProperty("paths").GetProperty(path).GetProperty(method), "description"),
            Does.Contain("**Permiso:** alcance `documents:write` o `invoices:write`."));

    [TestCase("/api/v1/documents/support-documents")]
    [TestCase("/api/v1/documents/support-documents/adjustment-notes")]
    [TestCase("/api/v1/documents/{id}/events")]
    public void A_support_document_or_radian_route_keeps_documents_write_only(string path) =>
        Assert.That(Text(_document.GetProperty("paths").GetProperty(path).GetProperty("post"), "description"),
            Does.Contain("**Permiso:** alcance `documents:write`.").And.Not.Contain("invoices:write"));

    [TestCase("/api/v1/documents/invoices")]
    [TestCase("/api/v1/documents/invoices/test-set/{testSetId}")]
    public void The_invoice_routes_do_not_say_they_ignore_health_fields(string path) =>
        Assert.That(_document.GetProperty("paths").GetProperty(path).GetProperty("post").GetProperty("description").GetString(),
            Does.Not.Contain(HealthOnlyInInvoice));

    /// <summary>
    /// Dos arranques de la API producen el mismo documento, byte a byte: el CI regenera el cliente y falla si cambia,
    /// así que un orden que varíe entre ejecuciones daría falsas alarmas.
    /// </summary>
    [Test]
    public async Task The_document_is_the_same_on_every_start()
    {
        using var other = new IdentityApiFactory();

        var again = await DocumentOf(other);

        Assert.That(again.GetRawText(), Is.EqualTo(_document.GetRawText()));
    }

    private static async Task<JsonElement> DocumentOf(IdentityApiFactory factory)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    }

    private IEnumerable<(string Name, JsonElement Operation)> Operations() =>
        _document.GetProperty("paths").EnumerateObject()
            .Where(path => !path.Name.StartsWith(TestOnlyPrefix, StringComparison.Ordinal))
            .SelectMany(path => path.Value.EnumerateObject()
                .Where(item => HttpMethods.Contains(item.Name))
                .Select(item => ($"{item.Name.ToUpperInvariant()} {path.Name}", item.Value)));

    private static IReadOnlyList<string> Names(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.EnumerateArray().Select(item => item.GetString()!).ToList() : [];

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
