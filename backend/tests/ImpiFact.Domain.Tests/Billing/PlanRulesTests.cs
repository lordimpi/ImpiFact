using ImpiFact.Domain.Billing;
using ImpiFact.Domain.Common;

namespace ImpiFact.Domain.Tests.Billing;

/// <summary>
/// Paquetes por familia (fase 7b, S2.1): una familia está en el plan si el plan tiene su fila de cupo; el plan por
/// defecto las incluye todas; mientras la familia esté incluida, el vencimiento y el agotamiento no cambian. La factura
/// del sector salud es una familia propia y sus notas siguen en la familia factura.
/// </summary>
public sealed class PlanRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 15, 0, 0, TimeSpan.Zero);

    [TestCase(PlanPeriod.Monthly)]
    [TestCase(PlanPeriod.Yearly)]
    [TestCase(PlanPeriod.Package)]
    public void A_family_without_a_quota_row_is_not_included(PlanPeriod period)
    {
        var allowance = PlanRules.Check(true, period, Now.AddDays(-1), null, included: false, quantity: 0, used: 0, now: Now);

        Assert.That(allowance, Is.EqualTo(PlanAllowance.FamilyNotIncluded));
    }

    [Test]
    public void The_default_period_includes_every_family()
    {
        var allowance = PlanRules.Check(true, PlanPeriod.Default, Now.AddYears(-3), null, included: false, quantity: 0, used: 0, now: Now);

        Assert.That(allowance, Is.EqualTo(PlanAllowance.Allowed));
    }

    [Test]
    public void An_inactive_plan_is_refused_as_inactive_even_for_a_family_it_does_not_include()
    {
        var allowance = PlanRules.Check(false, PlanPeriod.Package, Now.AddDays(-1), null, included: false, quantity: 0, used: 0, now: Now);

        Assert.That(allowance, Is.EqualTo(PlanAllowance.PlanInactive));
    }

    [TestCase(PlanPeriod.Monthly, PlanAllowance.MonthlyLimitReached)]
    [TestCase(PlanPeriod.Yearly, PlanAllowance.YearlyLimitReached)]
    [TestCase(PlanPeriod.Package, PlanAllowance.PackageLimitReached)]
    public void An_included_family_with_a_zero_quantity_is_used_up_as_before(PlanPeriod period, PlanAllowance expected)
    {
        var allowance = PlanRules.Check(true, period, Now.AddDays(-1), null, included: true, quantity: 0, used: 0, now: Now);

        Assert.That(allowance, Is.EqualTo(expected));
    }

    [Test]
    public void An_included_family_with_documents_left_is_allowed_and_expires_with_its_period()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PlanRules.Check(true, PlanPeriod.Monthly, Now.AddDays(-1), null, true, 10, 9, Now), Is.EqualTo(PlanAllowance.Allowed));
            Assert.That(PlanRules.Check(true, PlanPeriod.Monthly, Now.AddMonths(-1), null, true, 10, 0, Now),
                Is.EqualTo(PlanAllowance.MonthlyLimitReached));
        });
    }

    [Test]
    public void The_health_sector_invoice_has_its_own_family_and_its_notes_stay_in_the_invoice_family()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PlanFamilies.Of(DocumentKind.Invoice, healthSector: true), Is.EqualTo(DocumentKind.HealthInvoice));
            Assert.That(PlanFamilies.Of(DocumentKind.Invoice, healthSector: false), Is.EqualTo(DocumentKind.Invoice));
            Assert.That(PlanFamilies.Of(DocumentKind.SupportDocument, healthSector: true), Is.EqualTo(DocumentKind.SupportDocument));
            Assert.That((short)DocumentKind.HealthInvoice, Is.EqualTo(6));
        });
    }

    [Test]
    public void Every_family_has_a_stable_key_that_reads_back()
    {
        Assert.That(PlanFamilies.All.Select(PlanFamilies.KeyOf), Is.EqualTo(new[]
        {
            "invoice", "payroll", "equivalent_document", "support_document", "events", "health_invoice",
        }));
        foreach (var kind in PlanFamilies.All)
        {
            Assert.That(PlanFamilies.FromKey(PlanFamilies.KeyOf(kind)), Is.EqualTo(kind));
        }

        Assert.That(PlanFamilies.FromKey("radian"), Is.Null);
    }
}
