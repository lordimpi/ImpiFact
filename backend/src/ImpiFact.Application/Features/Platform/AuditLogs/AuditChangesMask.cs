using System.Text.Json;
using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions.Auditing;

namespace ImpiFact.Application.Features.Platform.AuditLogs;

/// <summary>
/// Enmascara al leer los cambios de un registro de auditoría (<c>changes</c>): toda propiedad cuyo nombre nombra un
/// secreto queda con el valor <c>***</c>, en cualquier nivel del JSON. El escritor de <c>audit_logs</c>
/// (<see cref="IAuditTrail"/>) no guarda secretos y además los enmascara al escribir; esto es la segunda barrera, por si
/// alguno se colara.
/// </summary>
/// <remarks>
/// Las reglas del nombre son las de <see cref="AuditChanges.IsSecret"/>. Un valor verdadero o falso no se enmascara: no
/// puede llevar un secreto, y así se lee una marca como <c>pin_changed: true</c>.
/// </remarks>
internal static class AuditChangesMask
{
    /// <summary>Lo que se muestra en lugar del valor de un secreto.</summary>
    public const string Masked = AuditChanges.Masked;

    /// <summary>Lee el texto JSON guardado y lo devuelve enmascarado; nulo si falta, no es JSON o no es un objeto.</summary>
    public static JsonObject? Mask(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(json) is JsonObject changes ? Mask(changes) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Una copia enmascarada del objeto; el original queda igual.</summary>
    public static JsonObject? Mask(JsonObject? changes) => changes is null ? null : AuditChanges.WithoutSecrets(changes);

    /// <summary>Si el nombre de una propiedad nombra un secreto.</summary>
    public static bool IsSecret(string name) => AuditChanges.IsSecret(name);
}
