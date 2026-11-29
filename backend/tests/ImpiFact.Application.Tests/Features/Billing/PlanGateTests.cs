using ImpiFact.Application.Abstractions.Billing;
using ImpiFact.Application.Features.Billing;
using ImpiFact.Application.Tests.Features.Documents.Issue;
using ImpiFact.Domain.Billing;
using ImpiFact.Domain.Common;

namespace ImpiFact.Application.Tests.Features.Billing;

/// <summary>
/// Revisión del plan antes de emitir, con las reglas y los mensajes de ApiDian (la implementación de referencia en
/// PHP; <c>InvoiceController::store</c>): plan inactivo, plan por defecto sin límites, mensual y anual por tiempo o por
/// cantidad, paquete por cantidad. Una empresa sin plan contratado no tiene límites.
/// </summary>
public sealed class PlanGateTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 15, 0, 0, TimeSpan.Zero);
    private static readonly Guid CompanyId = Guid.CreateVersion7();

    [Test]
    public async Task A_company_without_plan_may_issue()
    {
        var gate = Gate(current: null);

        Assert.That(await gate.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task An_inactive_plan_is_refused_with_the_php_message_whatever_its_period()
    {
        var gate = Gate(Current(PlanPeriod.Default, isActive: false));

        var refused = await gate.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None);

        Assert.That(refused, Is.EqualTo(BillingErrors.PlanInactive));
        Assert.That(refused!.Value.Message,
            Is.EqualTo("El plan en el que esta registrado la empresa se encuentra en el momento INACTIVO para enviar documentos electronicos..."));
    }

    [Test]
    public async Task The_default_period_has_no_limits()
    {
        var gate = Gate(Current(PlanPeriod.Default, quantity: 0, used: 999, startsAt: Now.AddYears(-5)));

        Assert.That(await gate.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None), Is.Null);
    }

    [TestCase(PlanPeriod.Monthly, "La empresa ha llegado al limite de tiempo/documentos del plan por mensualidad, por favor renueve su membresia...")]
    [TestCase(PlanPeriod.Yearly, "La empresa ha llegado al limite de tiempo/documentos del plan por anualidad, por favor renueve su membresia...")]
    [TestCase(PlanPeriod.Package, "La empresa ha llegado al limite de documentos del plan por paquetes, por favor renueve su membresia...")]
    public async Task A_plan_whose_documents_are_used_up_is_refused(PlanPeriod period, string message)
    {
        var gate = Gate(Current(period, quantity: 10, used: 10));

        var refused = await gate.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None);

        Assert.That(refused?.Code, Is.EqualTo("plan.limit_reached"));
        Assert.That(refused?.Message, Is.EqualTo(message));
        Assert.That(refused?.Type, Is.EqualTo(Abstractions.Results.ErrorType.Forbidden));
    }

    [TestCase(PlanPeriod.Monthly)]
    [TestCase(PlanPeriod.Yearly)]
    [TestCase(PlanPeriod.Package)]
    public async Task A_plan_with_documents_left_and_within_its_period_may_issue(PlanPeriod period)
    {
        var gate = Gate(Current(period, quantity: 10, used: 9));

        Assert.That(await gate.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None), Is.Null);
    }

    // Como el PHP: el mensual vence al mes de empezar y el anual al año, aunque queden documentos; el paquete no vence.
    [TestCase(PlanPeriod.Monthly, 1, 0, true)]
    [TestCase(PlanPeriod.Monthly, 0, 29, false)]
    [TestCase(PlanPeriod.Yearly, 12, 0, true)]
    [TestCase(PlanPeriod.Yearly, 11, 29, false)]
    [TestCase(PlanPeriod.Package, 60, 0, false)]
    public async Task Monthly_and_yearly_plans_expire_with_time(PlanPeriod period, int monthsAgo, int daysAgo, bool refused)
    {
        var gate = Gate(Current(period, quantity: 10, used: 0, startsAt: Now.AddMonths(-monthsAgo).AddDays(-daysAgo)));

        var result = await gate.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None);

        Assert.That(result is not null, Is.EqualTo(refused));
    }

    [Test]
    public async Task An_explicit_end_replaces_the_period_and_also_ends_a_package()
    {
        var expired = Gate(Current(PlanPeriod.Package, quantity: 10, used: 0, endsAt: Now));
        var extended = Gate(Current(PlanPeriod.Monthly, quantity: 10, used: 0, startsAt: Now.AddMonths(-3), endsAt: Now.AddDays(1)));

        Assert.That(await expired.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None), Is.EqualTo(BillingErrors.PackageLimitReached));
        Assert.That(await extended.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None), Is.Null);
    }

    // Fase 7b, S2.1: antes una familia sin fila de cupo valía 0 y respondía plan.limit_reached; ahora no está en el paquete.
    [TestCase(PlanPeriod.Monthly)]
    [TestCase(PlanPeriod.Yearly)]
    [TestCase(PlanPeriod.Package)]
    public async Task A_family_without_a_quota_row_is_not_in_the_package(PlanPeriod period)
    {
        var gate = Gate(Current(period, quantity: 10, used: 0, kind: DocumentKind.Payroll));

        var refused = await gate.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(refused?.Code, Is.EqualTo("plan.family_not_included"));
            Assert.That(refused?.Type, Is.EqualTo(Abstractions.Results.ErrorType.Forbidden));
            Assert.That(refused?.Message, Is.EqualTo(
                "El plan de la empresa no incluye la factura electrónica y sus notas. Solicite a su proveedor de ImpiFact que " +
                "agregue ese paquete al plan."));
        });
    }

    [TestCase(DocumentKind.Invoice, "la factura electrónica y sus notas")]
    [TestCase(DocumentKind.Payroll, "la nómina electrónica")]
    [TestCase(DocumentKind.EquivalentDocument, "el documento equivalente electrónico")]
    [TestCase(DocumentKind.SupportDocument, "el documento soporte y su nota de ajuste")]
    [TestCase(DocumentKind.Events, "los eventos RADIAN")]
    [TestCase(DocumentKind.HealthInvoice, "la factura del sector salud")]
    public void The_family_not_included_message_names_the_family(DocumentKind kind, string name)
    {
        Assert.That(BillingErrors.FamilyNotIncluded(kind).Message, Is.EqualTo(
            $"El plan de la empresa no incluye {name}. Solicite a su proveedor de ImpiFact que agregue ese paquete al plan."));
    }

    [Test]
    public async Task An_included_family_with_a_zero_quantity_is_still_used_up()
    {
        var gate = Gate(Current(PlanPeriod.Package, quantity: 0, used: 0, kind: DocumentKind.SupportDocument));

        Assert.That(await gate.CheckIssueAsync(CompanyId, DocumentKind.SupportDocument, CancellationToken.None),
            Is.EqualTo(BillingErrors.PackageLimitReached));
    }

    [Test]
    public async Task The_default_period_includes_a_family_without_a_quota_row()
    {
        var gate = Gate(Current(PlanPeriod.Default, quantity: 0, used: 0, kind: DocumentKind.Invoice));

        Assert.That(await gate.CheckIssueAsync(CompanyId, DocumentKind.HealthInvoice, CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task An_inactive_plan_answers_inactive_also_for_a_family_it_does_not_include()
    {
        var gate = Gate(Current(PlanPeriod.Package, isActive: false, kind: DocumentKind.Invoice));

        Assert.That(await gate.CheckIssueAsync(CompanyId, DocumentKind.HealthInvoice, CancellationToken.None), Is.EqualTo(BillingErrors.PlanInactive));
    }

    [Test]
    public async Task The_health_invoice_family_uses_its_own_quota_and_not_the_invoice_one()
    {
        var plan = new Plan { Id = 1, Name = "Plan", Period = PlanPeriod.Package, IsActive = true };
        var current = new CurrentPlan(
            Guid.CreateVersion7(),
            new PlanWithQuotas(plan, new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 10, [DocumentKind.HealthInvoice] = 2 }),
            Now.AddDays(-1),
            null,
            new Dictionary<DocumentKind, long> { [DocumentKind.Invoice] = 0, [DocumentKind.HealthInvoice] = 2 });
        var gate = Gate(current);

        Assert.Multiple(async () =>
        {
            Assert.That(await gate.CheckIssueAsync(CompanyId, DocumentKind.HealthInvoice, CancellationToken.None),
                Is.EqualTo(BillingErrors.PackageLimitReached));
            Assert.That(await gate.CheckIssueAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None), Is.Null);
        });
    }

    [Test]
    public async Task Counting_an_accepted_document_adds_it_to_the_current_company_plan()
    {
        var current = Current(PlanPeriod.Package);
        var store = new FakePlanStore { Current = current };

        await new PlanGate(store, new IssueClock(Now)).CountAcceptedAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None);

        Assert.That(store.Counted, Is.EqualTo(new[] { (CompanyId, current.CompanyPlanId, DocumentKind.Invoice) }));
    }

    [Test]
    public async Task Counting_without_a_plan_does_nothing()
    {
        var store = new FakePlanStore();

        await new PlanGate(store, new IssueClock(Now)).CountAcceptedAsync(CompanyId, DocumentKind.Invoice, CancellationToken.None);

        Assert.That(store.Counted, Is.Empty);
    }

    private static PlanGate Gate(CurrentPlan? current) => new(new FakePlanStore { Current = current }, new IssueClock(Now));

    private static CurrentPlan Current(
        PlanPeriod period,
        bool isActive = true,
        long quantity = 10,
        long used = 0,
        DateTimeOffset? startsAt = null,
        DateTimeOffset? endsAt = null,
        DocumentKind kind = DocumentKind.Invoice)
    {
        var plan = new Plan { Id = 1, Name = "Plan", Period = period, IsActive = isActive };
        return new CurrentPlan(
            Guid.CreateVersion7(),
            new PlanWithQuotas(plan, new Dictionary<DocumentKind, long> { [kind] = quantity }),
            startsAt ?? Now.AddDays(-1),
            endsAt,
            new Dictionary<DocumentKind, long> { [kind] = used });
    }
}
