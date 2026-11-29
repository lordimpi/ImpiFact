using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Billing;
using ImpiFact.Domain.Billing;
using ImpiFact.Domain.Common;

namespace ImpiFact.Application.Features.Billing;

/// <summary>Campos de un plan que escriben el alta (<c>createPlan</c>) y el guardado por id (<c>PUT plan</c>).</summary>
/// <param name="Health">Cantidad del paquete de la factura del sector salud; nulo si no llegó.</param>
/// <param name="Families">Familias que incluye el plan; nulo si no llegaron (ver <see cref="PlanWriter"/>).</param>
internal sealed record PlanValues(
    PlanPeriod Period, bool IsActive, string? Observations, long Invoice, long Payroll, long Events, long SupportDocument,
    long? Health = null, IReadOnlyCollection<DocumentKind>? Families = null);

/// <summary>
/// Escribe un plan y sus cantidades (<c>plan_quotas</c>), sea nuevo o ya existente. Para la auditoría (fase 7b, S3.4)
/// registra <c>plan.created</c> con todos los valores o <c>plan.updated</c> con los que cambiaron; si nada cambió, no
/// queda registro.
/// </summary>
/// <remarks>
/// Paquetes por familia (fase 7b, S2.1): el plan incluye una familia si tiene su fila de cupo. Con <c>families</c>, el
/// plan queda exactamente con esas familias y se quitan las filas de las demás (el consumo ya contado se conserva). Sin
/// <c>families</c>, un plan nuevo tiene las cuatro familias del PHP y uno existente conserva las suyas, así un cliente
/// del contrato del PHP no cambia los paquetes; en los dos casos, <c>qty_docs_health</c> agrega el paquete de salud.
/// </remarks>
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

        var included = Included(values, created, quotas.Keys);
        var quantities = new Dictionary<DocumentKind, long>();
        foreach (var (kind, _) in PlanResponse.QuotaFields)
        {
            quotas.TryGetValue(kind, out var quota);
            if (!included.Contains(kind))
            {
                if (quota is not null)
                {
                    plans.Remove(quota);
                }

                continue;
            }

            var quantity = QuantityOf(values, kind, quota);
            quantities[kind] = quantity;
            if (quota is not null)
            {
                quota.Quantity = quantity;
            }
            else
            {
                plans.Add(new PlanQuota { PlanId = id, DocumentKind = kind, Quantity = quantity });
            }
        }

        var after = AuditData(name, values.Period, values.IsActive, values.Observations, quantities);
        foreach (var field in new[] { "qty_docs_health", "families" }.Where(field => before.ContainsKey(field) && !after.ContainsKey(field)))
        {
            // El plan volvió a lo del contrato del PHP: el registro dice a qué valor.
            after[field] = field == "families" ? PlanResponse.FamilyKeys(PlanResponse.PhpFamilies) : null;
        }

        if (AuditChanges.Diff(before, after) is { } changes)
        {
            audit?.Record(new AuditEntry(
                created ? AuditActions.PlanCreated : AuditActions.PlanUpdated, AuditEntityTypes.Plan, id.ToString(), CompanyId: null, changes));
        }

        // El guardado pone las fechas con el mismo reloj al final de la solicitud; la respuesta las anticipa.
        return PlanResponse.From(plan, quantities, createdAt, now);
    }

    /// <summary>Las familias que queda incluyendo el plan (ver las observaciones de la clase).</summary>
    private static HashSet<DocumentKind> Included(PlanValues values, bool created, IEnumerable<DocumentKind> current)
    {
        if (values.Families is not null)
        {
            return values.Families.ToHashSet();
        }

        var included = created ? PlanResponse.PhpFamilies.ToHashSet() : current.ToHashSet();
        if (values.Health is not null)
        {
            included.Add(DocumentKind.HealthInvoice);
        }

        return included;
    }

    /// <summary>La cantidad de una familia incluida; la de salud, si no llegó, conserva la que tenía (o 0).</summary>
    private static long QuantityOf(PlanValues values, DocumentKind kind, PlanQuota? current) => kind switch
    {
        DocumentKind.Invoice => values.Invoice,
        DocumentKind.Payroll => values.Payroll,
        DocumentKind.Events => values.Events,
        DocumentKind.SupportDocument => values.SupportDocument,
        _ => values.Health ?? current?.Quantity ?? 0,
    };

    /// <summary>
    /// Los valores del plan con los nombres de la solicitud. El paquete de salud y las familias solo aparecen cuando no son
    /// los del contrato del PHP, así el registro de un plan con las cuatro familias es el de siempre.
    /// </summary>
    private static Dictionary<string, object?> AuditData(
        string name, PlanPeriod period, bool isActive, string? observations, IReadOnlyDictionary<DocumentKind, long> quantities)
    {
        var data = new Dictionary<string, object?>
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
        if (quantities.TryGetValue(DocumentKind.HealthInvoice, out var health))
        {
            data["qty_docs_health"] = health;
        }

        if (!quantities.Keys.ToHashSet().SetEquals(PlanResponse.PhpFamilies))
        {
            data["families"] = PlanResponse.FamilyKeys(quantities.Keys);
        }

        return data;
    }
}
