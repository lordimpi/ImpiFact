using System.Net;
using System.Net.Http.Json;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Identity;
using ImpiFact.Integration.Tests.DocumentIssue;
using Microsoft.EntityFrameworkCore;
using static ImpiFact.Integration.Tests.Roles.StaffCompany;

namespace ImpiFact.Integration.Tests.Roles;

/// <summary>
/// What each staff role of phase 7b may do through the real endpoints (T6, S5.1): the accountant only reads, the billing
/// assistant issues invoices (every variant) and their notes but no support document, adjustment note, RADIAN event or
/// configuration, and an API key with only <c>invoices:write</c> behaves like the assistant. The roles and keys that
/// existed before keep their behaviour.
/// </summary>
[TestFixture]
[Category("Integration")]
public sealed class StaffRoleAccessTests
{
    private static readonly Guid UnknownId = Guid.CreateVersion7();

    [Test]
    public async Task An_accountant_reads_and_exports_but_every_write_is_forbidden()
    {
        using var company = await StaffCompany.CreateAsync();
        var documentId = await IssueInvoiceAsync(company.CompanyKey);
        using var accountant = await company.SessionAsync(RoleNames.Accountant);

        var reads = new[]
        {
            "/api/v1/documents", $"/api/v1/documents/{documentId}", "/api/v1/documents/export.csv", "/api/v1/documents/export.xlsx",
            "/api/v1/dashboard/summary", "/api/v1/plans/current", "/api/v1/received-documents", "/api/v1/documents/batches",
            "/api/v1/notifications", $"/api/v1/companies/{company.Nit}/logo",
        };
        var readAnswers = new List<(string Route, HttpStatusCode Status)>();
        foreach (var route in reads)
        {
            using var response = await accountant.GetAsync(route);
            readAnswers.Add((route, response.StatusCode));
        }

        var writeAnswers = await SendAllAsync(accountant, Writes(company.Nit, documentId));

        Assert.Multiple(() =>
        {
            foreach (var (route, status) in readAnswers)
            {
                Assert.That(status, Is.Not.EqualTo(HttpStatusCode.Forbidden).And.Not.EqualTo(HttpStatusCode.Unauthorized), route);
            }

            Assert.That(readAnswers.Where(answer => answer.Route != $"/api/v1/companies/{company.Nit}/logo").Select(answer => answer.Status),
                Is.All.EqualTo(HttpStatusCode.OK), string.Join(", ", readAnswers));
            foreach (var (route, status) in writeAnswers)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.Forbidden), route);
            }
        });
    }

    [Test]
    public async Task A_billing_assistant_issues_invoices_aiu_invoices_and_credit_notes()
    {
        using var company = await StaffCompany.CreateAsync();
        using var assistant = await company.SessionAsync(RoleNames.BillingAssistant);

        using var invoice = await PostJsonAsync(assistant, "/api/v1/documents/invoices", Golden("invoice", "single-line-iva19"));
        using var aiu = await PostJsonAsync(assistant, "/api/v1/documents/invoices/aiu", Golden("invoice-aiu", "construction-contract"));
        using var creditNote = await PostJsonAsync(assistant, "/api/v1/documents/credit-notes", Golden("credit-note", "without-reference-invoice-period"));
        using var batch = await assistant.PostAsJsonAsync("/api/v1/documents/batches", new { name = $"lote-{company.Nit}" });
        using var customers = await assistant.GetAsync("/api/v1/customers");
        using var documents = await assistant.GetAsync("/api/v1/documents");

        Assert.Multiple(async () =>
        {
            Assert.That(invoice.StatusCode, Is.EqualTo(HttpStatusCode.OK), await invoice.Content.ReadAsStringAsync());
            Assert.That(aiu.StatusCode, Is.EqualTo(HttpStatusCode.OK), await aiu.Content.ReadAsStringAsync());
            Assert.That(creditNote.StatusCode, Is.EqualTo(HttpStatusCode.OK), await creditNote.Content.ReadAsStringAsync());
            Assert.That(batch.StatusCode, Is.EqualTo(HttpStatusCode.Created), await batch.Content.ReadAsStringAsync());
            Assert.That(customers.StatusCode, Is.EqualTo(HttpStatusCode.OK), "The masters an invoice needs.");
            Assert.That(documents.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task A_billing_assistant_gets_403_on_support_documents_radian_configuration_and_users()
    {
        using var company = await StaffCompany.CreateAsync();
        var documentId = await IssueInvoiceAsync(company.CompanyKey);
        using var assistant = await company.SessionAsync(RoleNames.BillingAssistant);

        var answers = await SendAllAsync(assistant, AssistantForbidden(company.Nit, documentId));

        Assert.Multiple(() =>
        {
            foreach (var (route, status) in answers)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.Forbidden), route);
            }
        });
    }

    [Test]
    public async Task An_api_key_with_only_invoices_write_behaves_like_the_billing_assistant()
    {
        using var company = await StaffCompany.CreateAsync();
        var documentId = await IssueInvoiceAsync(company.CompanyKey);
        using var key = await StaffRolesHost.Api.ClientWithNewKeyAsync(company.CompanyId, ApiScopes.InvoicesWrite);

        using var invoice = await PostJsonAsync(key, "/api/v1/documents/invoices", Golden("invoice", "single-line-iva19"));
        using var creditNote = await PostJsonAsync(key, "/api/v1/documents/credit-notes", Golden("credit-note", "without-reference-invoice-period"));
        var forbidden = await SendAllAsync(key, AssistantForbidden(company.Nit, documentId));

        Assert.Multiple(async () =>
        {
            Assert.That(invoice.StatusCode, Is.EqualTo(HttpStatusCode.OK), await invoice.Content.ReadAsStringAsync());
            Assert.That(creditNote.StatusCode, Is.EqualTo(HttpStatusCode.OK), await creditNote.Content.ReadAsStringAsync());
            foreach (var (route, status) in forbidden)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.Forbidden), route);
            }
        });
    }

    [Test]
    public async Task An_owner_still_configures_the_company_and_manages_the_users()
    {
        using var company = await StaffCompany.CreateAsync();
        using var owner = await company.SessionAsync(RoleNames.Owner);

        using var software = await owner.PutAsJsonAsync(
            $"/api/v1/companies/{company.Nit}/software", new { id = IssuerSetup.SoftwareId, pin = IssuerSetup.SoftwarePin });
        using var users = await owner.GetAsync($"/api/v1/companies/{company.Nit}/users");

        Assert.Multiple(async () =>
        {
            Assert.That(software.StatusCode, Is.EqualTo(HttpStatusCode.OK), await software.Content.ReadAsStringAsync());
            Assert.That(users.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task A_billing_assistant_cannot_regenerate_or_email_a_support_document()
    {
        using var company = await StaffCompany.CreateAsync();
        var documentId = await AcceptedSupportDocumentAsync(company);
        using var assistant = await company.SessionAsync(RoleNames.BillingAssistant);

        var answers = await SendAllAsync(assistant, SupportMaintenance(documentId));

        Assert.Multiple(() =>
        {
            foreach (var (route, status) in answers)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.Forbidden), route);
            }
        });
    }

    [Test]
    public async Task A_seller_still_regenerates_the_pdf_of_a_support_document()
    {
        using var company = await StaffCompany.CreateAsync();
        var documentId = await AcceptedSupportDocumentAsync(company);
        using var seller = await company.SessionAsync(RoleNames.Seller);

        using var response = await SendAsync(seller, HttpMethod.Post, $"/api/v1/documents/{documentId}/pdf/regenerate");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task A_seller_still_issues_invoices_but_does_not_configure()
    {
        using var company = await StaffCompany.CreateAsync();
        using var seller = await company.SessionAsync(RoleNames.Seller);

        using var invoice = await PostJsonAsync(seller, "/api/v1/documents/invoices", Golden("invoice", "single-line-iva19"));
        using var users = await seller.GetAsync($"/api/v1/companies/{company.Nit}/users");
        using var software = await SendAsync(seller, HttpMethod.Put, $"/api/v1/companies/{company.Nit}/software");

        Assert.Multiple(async () =>
        {
            Assert.That(invoice.StatusCode, Is.EqualTo(HttpStatusCode.OK), await invoice.Content.ReadAsStringAsync());
            Assert.That(users.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(software.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task A_customer_still_reads_and_issues_nothing()
    {
        using var company = await StaffCompany.CreateAsync();
        using var customer = await company.SessionAsync(await company.AddCustomerAsync());

        using var documents = await customer.GetAsync("/api/v1/documents");
        using var invoice = await PostJsonAsync(customer, "/api/v1/documents/invoices", Golden("invoice", "single-line-iva19"));

        Assert.Multiple(() =>
        {
            Assert.That(documents.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invoice.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task A_documents_write_key_still_reaches_the_support_document_and_radian_routes()
    {
        using var company = await StaffCompany.CreateAsync();
        var documentId = await IssueInvoiceAsync(company.CompanyKey);
        using var key = await StaffRolesHost.Api.ClientWithNewKeyAsync(company.CompanyId, ApiScopes.DocumentsWrite);

        using var supportDocument = await PostJsonAsync(key, "/api/v1/documents/support-documents", Golden("support-document", "resident-seller"));
        using var radianEvent = await SendAsync(key, HttpMethod.Post, $"/api/v1/documents/{documentId}/events");

        Assert.Multiple(() =>
        {
            Assert.That(supportDocument.StatusCode, Is.Not.EqualTo(HttpStatusCode.Forbidden).And.Not.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(radianEvent.StatusCode, Is.Not.EqualTo(HttpStatusCode.Forbidden).And.Not.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    /// <summary>Every write route the accountant must not reach: issuing, masters, batches, configuration, users, keys and RADIAN.</summary>
    private static IEnumerable<(HttpMethod Method, string Route)> Writes(string nit, Guid documentId) =>
    [
        (HttpMethod.Post, "/api/v1/documents/invoices"),
        (HttpMethod.Post, "/api/v1/documents/invoices/aiu"),
        (HttpMethod.Post, "/api/v1/documents/invoices/mandate"),
        (HttpMethod.Post, "/api/v1/documents/invoices/transport"),
        (HttpMethod.Post, "/api/v1/documents/invoices/export"),
        (HttpMethod.Post, "/api/v1/documents/invoices/contingency"),
        (HttpMethod.Post, "/api/v1/documents/invoices/dian-contingency"),
        (HttpMethod.Post, "/api/v1/documents/invoices/test-set/abc"),
        (HttpMethod.Post, "/api/v1/documents/credit-notes"),
        (HttpMethod.Post, "/api/v1/documents/debit-notes"),
        (HttpMethod.Post, "/api/v1/documents/invoices/preview"),
        (HttpMethod.Post, "/api/v1/documents/calculate"),
        (HttpMethod.Post, "/api/v1/documents/batches"),
        (HttpMethod.Post, $"/api/v1/documents/{documentId}/email"),
        (HttpMethod.Post, $"/api/v1/documents/{documentId}/pdf/regenerate"),
        (HttpMethod.Post, "/api/v1/customers"),
        (HttpMethod.Post, "/api/v1/products"),
        .. AssistantForbidden(nit, documentId),
    ];

    /// <summary>What the billing assistant must not reach: support document family, RADIAN, configuration, users and keys.</summary>
    private static IEnumerable<(HttpMethod Method, string Route)> AssistantForbidden(string nit, Guid documentId) =>
    [
        (HttpMethod.Post, "/api/v1/documents/support-documents"),
        (HttpMethod.Post, "/api/v1/documents/support-documents/test-set/abc"),
        (HttpMethod.Post, "/api/v1/documents/support-documents/adjustment-notes"),
        (HttpMethod.Post, $"/api/v1/documents/{documentId}/events"),
        (HttpMethod.Post, "/api/v1/received-documents"),
        (HttpMethod.Post, $"/api/v1/received-documents/{UnknownId}/events"),
        (HttpMethod.Put, $"/api/v1/companies/{nit}/software"),
        (HttpMethod.Put, $"/api/v1/companies/{nit}/resolution"),
        (HttpMethod.Get, $"/api/v1/companies/{nit}"),
        (HttpMethod.Get, $"/api/v1/companies/{nit}/users"),
        (HttpMethod.Patch, $"/api/v1/companies/{nit}/users/{UnknownId}"),
        (HttpMethod.Post, "/api/v1/users"),
        (HttpMethod.Post, "/api/v1/api-keys"),
    ];

    private static async Task<List<(string Route, HttpStatusCode Status)>> SendAllAsync(
        HttpClient client, IEnumerable<(HttpMethod Method, string Route)> requests)
    {
        var answers = new List<(string Route, HttpStatusCode Status)>();
        foreach (var (method, route) in requests)
        {
            using var response = await SendAsync(client, method, route);
            answers.Add(($"{method} {route}", response.StatusCode));
        }

        return answers;
    }

    private static (HttpMethod Method, string Route)[] SupportMaintenance(Guid documentId) =>
    [
        (HttpMethod.Post, $"/api/v1/documents/{documentId}/pdf/regenerate"),
        (HttpMethod.Post, $"/api/v1/documents/{documentId}/attached-document/regenerate"),
        (HttpMethod.Post, $"/api/v1/documents/{documentId}/email"),
    ];

    /// <summary>An invoice turned into an accepted support document (type 11, status Accepted), as the DIAN would leave it.</summary>
    private static async Task<Guid> AcceptedSupportDocumentAsync(StaffCompany company)
    {
        var documentId = await IssueInvoiceAsync(company.CompanyKey);
        await using var scope = StaffRolesHost.Api.OpenScope(company.CompanyId, null, ActorType.System);
        Assert.That(await scope.Db.Database.ExecuteSqlInterpolatedAsync(
            $"update documents set document_type_id = 11, status = 4 where id = {documentId}"), Is.EqualTo(1));
        return documentId;
    }

    private static async Task<Guid> IssueInvoiceAsync(HttpClient client)
    {
        using var issued = await PostJsonAsync(client, "/api/v1/documents/invoices", Golden("invoice", "two-lines-discounts-iva19"));
        var body = await ReadAsync(issued);
        Assert.That(issued.StatusCode, Is.EqualTo(HttpStatusCode.OK), body.GetRawText());
        return body.GetProperty("document").GetProperty("id").GetGuid();
    }
}
