using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Billing;
using ImpiFact.Domain.Billing;
using ImpiFact.Domain.Common;

namespace ImpiFact.Application.Features.Billing;

/// <summary>Campos de un plan que escriben el alta (<c>createPlan</c>) y el guardado por id (<c>PUT plan</c>).</summary>
internal sealed record PlanValues(
    PlanPeriod Period, bool IsActive, string? Observations, long Invoice, long Payroll, long Events, long SupportDocument);

/// <summary>
/// Escribe un plan y sus cuatro cantidades (<c>plan_quotas</c>), sea nuevo o ya existente. Para la auditoría (fase 7b,
/// S3.4) registra <c>plan.created</c> con todos los valores o <c>plan.updated</c> con los que cambiaron; si nada cambió,
/// no queda registro.
/// </summary>
internal static class PlanWriter
{
    /// <param name="plan">El plan ya cargado con rastreo, o nulo si hay que crearlo con <paramref name="id"/>.</param>
    /// <param name="audit">El rastro de auditoría; nulo solo en las pruebas que arman el caso de uso a mano.</param>
    public static async Task<PlanResponse> SaveAsync(
        IPlanStore plans, Plan? plan, int id, string name, PlanValues values, DateTimeOffset now, CancellationToken ct, IAuditTrail? audit = null)
    {
        var createdAt = plan?.CreatedAt ?? now;
        var created = plan is null;
        var quotas = (await plans.FindQuotasAsync(id, ct)).ToDictionary(quota => quota.DocumentKind);
        var before = plan is null
            ? new Dictionary<string, object?>()
            : AuditData(plan.Name, plan.Period, plan.IsActive, plan.Observations, quotas.ToDictionary(pair => pair.Key, pair => pair.Value.Quantity));
        if (plan is null)
        {
            plan = new Plan { Id = id, Name = name };
            plans.Add(plan);
        }

        plan.Name = name;
        plan.Period = values.Period;
        plan.IsActive = values.IsActive;
        plan.Observations = values.Observations;

        var quantities = new Dictionary<DocumentKind, long>
        {
            [DocumentKind.Invoice] = values.Invoice,
            [DocumentKind.Payroll] = values.Payroll,
            [DocumentKind.Events] = values.Events,
            [DocumentKind.SupportDocument] = values.SupportDocument,
        };
        foreach (var (kind, quantity) in quantities)
        {
            if (quotas.TryGetValue(kind, out var quota))
            {
                quota.Quantity = quantity;
            }
            else
            {
                plans.Add(new PlanQuota { PlanId = id, DocumentKind = kind, Quantity = quantity });
            }
        }

        if (AuditChanges.Diff(before, AuditData(name, values.Period, values.IsActive, values.Observations, quantities)) is { } changes)
        {
            audit?.Record(new AuditEntry(
                created ? AuditActions.PlanCreated : AuditActions.PlanUpdated, AuditEntityTypes.Plan, id.ToString(), CompanyId: null, changes));
        }

        // El guardado pone las fechas con el mismo reloj al final de la solicitud; la respuesta las anticipa.
        return PlanResponse.From(plan, quantities, createdAt, now);
    }

    /// <summary>Los valores del plan con los nombres de la solicitud.</summary>
    private static Dictionary<string, object?> AuditData(
        string name, PlanPeriod period, bool isActive, string? observations, IReadOnlyDictionary<DocumentKind, long> quantities) => new()
    {
        ["name"] = name,
        ["period"] = (int)period,
        ["is_active"] = isActive,
        ["observations"] = observations,
        ["qty_docs_invoice"] = quantities.GetValueOrDefault(DocumentKind.Invoice),
        ["qty_docs_payroll"] = quantities.GetValueOrDefault(DocumentKind.Payroll),
        ["qty_docs_radian"] = quantities.GetValueOrDefault(DocumentKind.Events),
        ["qty_docs_ds"] = quantities.GetValueOrDefault(DocumentKind.SupportDocument),
    };
}
