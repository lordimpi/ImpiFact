namespace ImpiFact.Domain.Common;

/// <summary>
/// Familia de documentos electrónicos (Modelo de datos detallado, sección 3.3). Separa el ambiente, el software
/// y las cuotas de plan de cada familia; se guarda como <c>smallint</c>.
/// </summary>
public enum DocumentKind : short
{
    /// <summary>Factura electrónica y sus notas crédito y débito.</summary>
    Invoice = 1,

    /// <summary>Nómina electrónica.</summary>
    Payroll = 2,

    /// <summary>Documento equivalente electrónico.</summary>
    EquivalentDocument = 3,

    /// <summary>Documento soporte en adquisiciones a no obligados a facturar.</summary>
    SupportDocument = 4,

    /// <summary>Eventos RADIAN (registro de la factura electrónica como título valor).</summary>
    Events = 5,

    /// <summary>
    /// Factura del sector salud (fase 7b, S2.1): solo es una familia de los paquetes del plan, con su propio cupo. Para
    /// el ambiente, el software y la numeración sigue siendo una factura (<see cref="Invoice"/>), y sus notas también.
    /// </summary>
    HealthInvoice = 6,
}

/// <summary>
/// Familias de los paquetes del plan (fase 7b, S2.1): las cinco familias de documentos más la factura del sector salud,
/// que se vende aparte. Cada una tiene una clave estable en snake_case para el JSON de la API y del panel. Está en Common
/// porque la usan Billing, Documents y el tablero, y un módulo no usa las piezas de otro.
/// </summary>
public static class PlanFamilies
{
    /// <summary>Todas las familias, en el orden de <see cref="DocumentKind"/>.</summary>
    public static readonly IReadOnlyList<DocumentKind> All =
    [
        DocumentKind.Invoice, DocumentKind.Payroll, DocumentKind.EquivalentDocument, DocumentKind.SupportDocument, DocumentKind.Events,
        DocumentKind.HealthInvoice,
    ];

    /// <summary>
    /// Familia del plan de un documento: la de su tipo, salvo la factura del sector salud, que consume el cupo de
    /// <see cref="DocumentKind.HealthInvoice"/>. Sus notas no tienen <c>health_fields</c> y siguen en la familia factura.
    /// </summary>
    /// <param name="family">Familia del tipo de documento (ambiente, software y numeración).</param>
    /// <param name="healthSector">Verdadero si es una factura con los campos del sector salud.</param>
    public static DocumentKind Of(DocumentKind family, bool healthSector) =>
        healthSector && family == DocumentKind.Invoice ? DocumentKind.HealthInvoice : family;

    /// <summary>Clave de la familia en el JSON, la misma del tablero (<c>events</c> son los eventos RADIAN).</summary>
    public static string KeyOf(DocumentKind kind) => kind switch
    {
        DocumentKind.Invoice => "invoice",
        DocumentKind.Payroll => "payroll",
        DocumentKind.EquivalentDocument => "equivalent_document",
        DocumentKind.SupportDocument => "support_document",
        DocumentKind.Events => "events",
        DocumentKind.HealthInvoice => "health_invoice",
        _ => kind.ToString(),
    };

    /// <summary>La familia de una clave de <see cref="KeyOf"/>; nulo si la clave no es de ninguna.</summary>
    public static DocumentKind? FromKey(string? key) =>
        All.Where(kind => KeyOf(kind) == key).Select(kind => (DocumentKind?)kind).FirstOrDefault();
}

/// <summary>
/// Quién originó una acción: el mismo orden que <c>ActorType</c> de la capa de aplicación, para que el valor se
/// copie sin traducir. Se guarda como <c>smallint</c> en <c>documents.created_by_type</c> y <c>audit_logs.actor_type</c>.
/// </summary>
public enum ActorKind : short
{
    Anonymous = 0,
    User = 1,
    ApiKey = 2,
    Platform = 3,
    System = 4,
}
