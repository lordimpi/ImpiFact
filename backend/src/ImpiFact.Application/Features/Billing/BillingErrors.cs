using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Domain.Common;

namespace ImpiFact.Application.Features.Billing;

/// <summary>Errores esperados del módulo Billing (planes y consumo). Los textos que vienen del PHP se conservan tal cual.</summary>
public static class BillingErrors
{
    /// <summary>Texto del PHP (<c>InvoiceController::store</c>, <c>type_plan->state == false</c>).</summary>
    public static readonly Error PlanInactive = new(
        "plan.inactive",
        "El plan en el que esta registrado la empresa se encuentra en el momento INACTIVO para enviar documentos electronicos...",
        ErrorType.Forbidden);

    /// <summary>Texto del PHP para el plan mensual (periodo 1) vencido o agotado.</summary>
    public static readonly Error MonthlyLimitReached = new(
        "plan.limit_reached",
        "La empresa ha llegado al limite de tiempo/documentos del plan por mensualidad, por favor renueve su membresia...",
        ErrorType.Forbidden);

    /// <summary>Texto del PHP para el plan anual (periodo 2) vencido o agotado.</summary>
    public static readonly Error YearlyLimitReached = new(
        "plan.limit_reached",
        "La empresa ha llegado al limite de tiempo/documentos del plan por anualidad, por favor renueve su membresia...",
        ErrorType.Forbidden);

    /// <summary>Texto del PHP para el paquete (periodo 3) agotado.</summary>
    public static readonly Error PackageLimitReached = new(
        "plan.limit_reached",
        "La empresa ha llegado al limite de documentos del plan por paquetes, por favor renueve su membresia...",
        ErrorType.Forbidden);

    /// <summary>
    /// El plan no incluye la familia del documento (fase 7b, S2.1): no tiene su fila de cupo. Es distinto de
    /// <c>plan.limit_reached</c>, que es para una familia incluida que se agotó o venció. Texto propio, sin equivalente
    /// en el PHP.
    /// </summary>
    public static Error FamilyNotIncluded(DocumentKind kind) => new(
        "plan.family_not_included",
        $"El plan de la empresa no incluye {FamilyName(kind)}. Solicite a su proveedor de ImpiFact que agregue ese paquete al plan.",
        ErrorType.Forbidden);

    /// <summary>Nombre de la familia en los mensajes, con su artículo.</summary>
    private static string FamilyName(DocumentKind kind) => kind switch
    {
        DocumentKind.Invoice => "la factura electrónica y sus notas",
        DocumentKind.Payroll => "la nómina electrónica",
        DocumentKind.EquivalentDocument => "el documento equivalente electrónico",
        DocumentKind.SupportDocument => "el documento soporte y su nota de ajuste",
        DocumentKind.Events => "los eventos RADIAN",
        DocumentKind.HealthInvoice => "la factura del sector salud",
        _ => kind.ToString(),
    };

    /// <summary>Administrar planes es una operación de plataforma (credencial sin empresa con alcance <c>platform:*</c>).</summary>
    public static readonly Error PlatformOnly = new(
        "plan.platform_only",
        "Solo la plataforma puede administrar los planes.",
        ErrorType.Forbidden);

    /// <summary>
    /// El plan no existe. El PHP respondía un 500 con el texto de la excepción de Laravel (<c>firstOrFail</c>); aquí es
    /// un 404.
    /// </summary>
    public static Error PlanNotFound(int planId) => new(
        "plan.not_found",
        $"No existe el plan con ID {planId}.",
        ErrorType.NotFound);

    public static readonly Error CompanyNotFound = new(
        "company.not_found",
        "No existe una empresa con ese NIT.",
        ErrorType.NotFound);
}
