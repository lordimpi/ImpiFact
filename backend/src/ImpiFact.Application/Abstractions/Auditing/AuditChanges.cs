using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ImpiFact.Application.Abstractions.Auditing;

/// <summary>
/// Arma la parte <c>changes</c> de un registro de auditoría y la limpia de secretos. Un caso de uso describe lo que
/// guarda como pares «campo: valor» con nombres en snake_case; <see cref="Diff"/> deja solo lo que cambió, con el valor
/// nuevo.
/// </summary>
public static class AuditChanges
{
    /// <summary>Lo que queda en lugar del valor de un secreto.</summary>
    public const string Masked = "***";

    private static readonly string[] SecretRoots =
    [
        "cipher", "hash", "secret", "token", "password", "passwd", "passphrase", "privatekey", "apikey", "signingkey",
        "masterkey", "authorization", "cookie", "pfx", "pkcs12",
    ];

    private static readonly HashSet<string> SecretWords = new(StringComparer.Ordinal) { "pin", "pwd", "bytes", "p12" };

    /// <summary>
    /// Los campos de <paramref name="after"/> cuyo valor es distinto del de <paramref name="before"/> (o que no estaban),
    /// con el valor nuevo; nulo si nada cambió. Los valores se comparan ya convertidos a JSON.
    /// </summary>
    public static JsonObject? Diff(IReadOnlyDictionary<string, object?> before, IReadOnlyDictionary<string, object?> after)
    {
        var changes = new JsonObject();
        foreach (var (field, value) in after)
        {
            var node = ToNode(value);
            if (!before.TryGetValue(field, out var old) || !JsonNode.DeepEquals(ToNode(old), node))
            {
                changes[field] = node;
            }
        }

        return changes.Count == 0 ? null : changes;
    }

    /// <summary>Todos los campos con su valor, por ejemplo para algo recién creado.</summary>
    public static JsonObject Of(IReadOnlyDictionary<string, object?> values) =>
        new(values.Select(pair => KeyValuePair.Create(pair.Key, ToNode(pair.Value))));

    /// <summary>
    /// Una copia donde todo valor cuyo nombre nombra un secreto (en cualquier nivel) queda como <see cref="Masked"/>. Un
    /// valor verdadero o falso se deja: no puede llevar un secreto, y así una marca como <c>pin_changed: true</c> se lee.
    /// </summary>
    public static JsonObject WithoutSecrets(JsonObject changes) => (JsonObject)MaskNode(changes)!;

    /// <summary>
    /// Si el nombre de una propiedad nombra un secreto. Se compara sin mayúsculas y sin separadores (<c>PinCipher</c>,
    /// <c>pin_cipher</c> y <c>pinCipher</c> son lo mismo). Es secreto si contiene una raíz de secreto (cifrados, hashes,
    /// tokens, contraseñas, llaves), si una de sus palabras es <c>pin</c>, <c>pwd</c>, <c>bytes</c> o <c>p12</c>, o si es
    /// exactamente <c>certificate</c> (el certificado en Base64 del cuerpo de la subida).
    /// </summary>
    public static bool IsSecret(string name)
    {
        var words = Words(name);
        var compact = string.Concat(words);
        return compact == "certificate"
            || SecretRoots.Any(root => compact.Contains(root, StringComparison.Ordinal))
            || words.Any(SecretWords.Contains);
    }

    private static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        JsonNode node => node.DeepClone(),
        _ => JsonSerializer.SerializeToNode(value, value.GetType()),
    };

    private static JsonNode? MaskNode(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj.Select(property =>
            KeyValuePair.Create(property.Key, IsSecret(property.Key) && !IsBoolean(property.Value)
                ? JsonValue.Create(Masked)
                : MaskNode(property.Value)))),
        JsonArray array => new JsonArray([.. array.Select(MaskNode)]),
        _ => node?.DeepClone(),
    };

    private static bool IsBoolean(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False;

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
