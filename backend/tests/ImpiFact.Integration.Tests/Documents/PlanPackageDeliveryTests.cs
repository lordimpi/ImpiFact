using System.Text.Json.Nodes;
using ImpiFact.Dian.Soap;
using ImpiFact.Domain.Billing;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Documents;
using ImpiFact.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// Same namespace as the delivery tests, whose host (DianSendHost) runs the real outbox against a fake DIAN.
namespace ImpiFact.Integration.Tests.DianSend;

/// <summary>
/// Packages by family when the DIAN accepts (phase 7b, S2.1): an accepted health-sector invoice (variant <c>health</c>)
/// counts in the HealthInvoice quota, while a standard invoice and a credit note keep counting in the invoice quota.
/// </summary>
[TestFixture]
[Category("Integration")]
public sealed class PlanPackageDeliveryTests
{
    private static int planSequence = 3300;

    [Test]
    public async Task An_accepted_health_invoice_counts_in_the_health_package_and_its_note_in_the_invoice_one()
    {
        await using var host = await DianSendHost.StartAsync();
        var issuer = await host.CreateIssuerAsync();
        var companyPlanId = await AssignPlanAsync(host, issuer);
        var health = await host.CreateDocumentAsync(issuer);
        await MarkHealthAsync(host, health.Id);
        await AcceptAsync(host);
        await host.CreateDocumentAsync(issuer);
        await AcceptAsync(host);
        await host.CreateDocumentAsync(issuer, documentTypeId: 4);
        await AcceptAsync(host);

        await using var scope = host.OpenScope();
        var usage = await scope.ServiceProvider.GetRequiredService<ImpiFactDbContext>().Set<PlanUsage>().AsNoTracking()
            .Where(row => row.CompanyPlanId == companyPlanId).OrderBy(row => row.DocumentKind).Select(row => new { row.DocumentKind, row.Used })
            .ToListAsync();
        Assert.Multiple(async () =>
        {
            Assert.That((await host.DocumentAsync(health.Id)).Status, Is.EqualTo(DocumentStatus.Accepted));
            Assert.That(usage.Select(row => (row.DocumentKind, row.Used)),
                Is.EqualTo(new[] { (DocumentKind.Invoice, 2L), (DocumentKind.HealthInvoice, 1L) }));
        });
    }

    /// <summary>
    /// Sends the queued document and the DIAN accepts it. One document per batch: two invoices sent in the same batch would race
    /// for the same ZIP counter.
    /// </summary>
    private static async Task AcceptAsync(DianSendHost host)
    {
        host.Dian.Reply(DianReplies.SendBillSync(true, "00"));
        await host.RunOutboxAsync();
    }

    /// <summary>Gives the document the extensions the issue writes for a health-sector invoice.</summary>
    private static async Task MarkHealthAsync(DianSendHost host, Guid documentId)
    {
        await using var scope = host.OpenScope();
        var db = scope.ServiceProvider.GetRequiredService<ImpiFactDbContext>();
        var document = await db.Set<Document>().IgnoreQueryFilters().SingleAsync(row => row.Id == documentId);
        db.Entry(document).Property(row => row.Extensions).CurrentValue = new JsonObject { ["variant"] = "health" };
        await db.SaveChangesAsync();
    }

    private static async Task<Guid> AssignPlanAsync(DianSendHost host, TestIssuer issuer)
    {
        var planId = Interlocked.Increment(ref planSequence);
        await using var scope = host.OpenScope();
        var db = scope.ServiceProvider.GetRequiredService<ImpiFactDbContext>();
        db.Add(new Plan { Id = planId, Name = $"Salud {planId}", Period = PlanPeriod.Package, IsActive = true });
        db.Add(new PlanQuota { PlanId = planId, DocumentKind = DocumentKind.Invoice, Quantity = 100 });
        db.Add(new PlanQuota { PlanId = planId, DocumentKind = DocumentKind.HealthInvoice, Quantity = 100 });
        var companyPlan = new CompanyPlan { CompanyId = issuer.CompanyId, PlanId = planId, StartsAt = host.Clock.UtcNow.AddDays(-1), IsActive = true };
        db.Add(companyPlan);
        await db.SaveChangesAsync();
        return companyPlan.Id;
    }
}
