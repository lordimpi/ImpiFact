namespace ImpiFact.Application.Abstractions.Identity;

/// <summary>
/// Alcances (scopes) que puede tener una API key (llave de acceso de una integración): cada uno habilita un grupo
/// de operaciones (Arquitectura detallada, sección 9.2). Se guardan separados por coma en <c>api_keys.scopes</c>.
/// </summary>
public static class ApiScopes
{
    /// <summary>Emitir documentos (facturas, notas, eventos).</summary>
    public const string DocumentsWrite = "documents:write";

    /// <summary>Consultar documentos y descargar sus archivos.</summary>
    public const string DocumentsRead = "documents:read";

    /// <summary>Cambiar la configuración de la empresa: datos, ambiente, software, certificado y resoluciones.</summary>
    public const string ConfigWrite = "config:write";

    /// <summary>
    /// Emitir solo facturas (con todas sus variantes) y sus notas crédito y débito, con sus lotes, el cálculo, la vista
    /// previa y los maestros que necesitan (fase 7b). No emite documento soporte ni su nota de ajuste, no envía eventos
    /// RADIAN y no configura. <see cref="DocumentsWrite"/> lo incluye: toda ruta que acepta este alcance también acepta
    /// <c>documents:write</c>.
    /// </summary>
    public const string InvoicesWrite = "invoices:write";

    /// <summary>Administrar la plataforma (empresas, planes y revendedores). Solo lo tienen las llaves sin empresa.</summary>
    public const string Platform = "platform:*";

    public static IReadOnlyList<string> All { get; } = [DocumentsWrite, DocumentsRead, ConfigWrite, Platform, InvoicesWrite];

    /// <summary>
    /// Si una credencial con <paramref name="held"/> cubre <paramref name="scope"/>: lo tiene, o es
    /// <see cref="InvoicesWrite"/> y tiene <see cref="DocumentsWrite"/>, que lo incluye.
    /// </summary>
    public static bool Covers(IEnumerable<string> held, string scope)
    {
        var scopes = held as ICollection<string> ?? [.. held];
        return scopes.Contains(scope) || (scope == InvoicesWrite && scopes.Contains(DocumentsWrite));
    }
}
