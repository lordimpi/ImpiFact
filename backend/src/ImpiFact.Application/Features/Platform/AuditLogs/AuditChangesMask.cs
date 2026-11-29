using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ImpiFact.Application.Features.Platform.AuditLogs;

/// <summary>
/// Enmascara al leer los cambios de un registro de auditoría (<c>changes</c>): toda propiedad cuyo nombre nombra un
/// secreto queda con el valor <c>***</c>, en cualquier nivel del JSON. El escritor de <c>audit_logs</c> ya no debe
/// guardar secretos (<c>AuditLog.Changes</c>); esto es la segunda barrera, por si alguno se colara.
/// </summary>
/// <remarks>
/// El nombre se compara sin mayúsculas y sin separadores (<c>PinCipher</c>, <c>pin_cipher</c> y <c>pinCipher</c> son
/// lo mismo). Es secreto si contiene una de las raíces de <see cref="SecretRoots"/> (cifrados, hashes, tokens,
/// contraseñas, llaves), si una de sus palabras es de <see cref="SecretWords"/> (el PIN del software, los bytes del
/// certificado) o si es exactamente <c>certificate</c> (el certificado en Base64 del cuerpo de la subida).
/// </remarks>
internal static class AuditChangesMask
{
    /// <summary>Lo que se muestra en lugar del valor de un secreto.</summary>
    public const string Masked = "***";

    private static readonly string[] SecretRoots =
    [
        "cipher", "hash", "secret", "token", "password", "passwd", "passphrase", "privatekey", "apikey", "signingkey",
        "masterkey", "authorization", "cookie", "pfx", "pkcs12",
    ];

    private static readonly HashSet<string> SecretWords = new(StringComparer.Ordinal) { "pin", "pwd", "bytes", "p12" };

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
    public static JsonObject? Mask(JsonObject? changes) => changes is null ? null : (JsonObject)MaskNode(changes)!;

    /// <summary>Si el nombre de una propiedad nombra un secreto.</summary>
    public static bool IsSecret(string name)
    {
        var words = Words(name);
        var compact = string.Concat(words);
        return compact == "certificate"
            || SecretRoots.Any(root => compact.Contains(root, StringComparison.Ordinal))
            || words.Any(SecretWords.Contains);
    }

    private static JsonNode? MaskNode(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj.Select(property =>
            KeyValuePair.Create(property.Key, IsSecret(property.Key) ? JsonValue.Create(Masked) : MaskNode(property.Value)))),
        JsonArray array => new JsonArray([.. array.Select(MaskNode)]),
        _ => node?.DeepClone(),
    };

    /// <summary>
    /// Las palabras del nombre en minúsculas: corta en cada carácter que no es letra ni dígito y donde una minúscula o un
    /// dígito va seguido de una mayúscula (<c>SoftwarePin</c> da <c>software</c> y <c>pin</c>).
    /// </summary>
    private static List<string> Words(string name)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var ch = name[i];
            if (!char.IsLetterOrDigit(ch))
            {
                Flush();
                continue;
            }

            if (char.IsUpper(ch) && i > 0 && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1])))
            {
                Flush();
            }

            current.Append(char.ToLowerInvariant(ch));
        }

        Flush();
        return words;

        void Flush()
        {
            if (current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }
        }
    }
}
