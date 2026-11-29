using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Features.Platform.AuditLogs;

namespace ImpiFact.Application.Tests.Auditing;

/// <summary>
/// The secret-name rule shared by the audit writer and the viewer mask (phase 7b, T3c, S3.3 and S3.4), with the names an
/// independent verifier found unmasked: Spanish words (<c>clave</c>, <c>contraseña</c>), the technical key, any name ending
/// in <c>key</c>, the PIN in upper case or glued to another word, and a certificate in Base64.
/// </summary>
public sealed class AuditSecretNameTests
{
    [TestCase("PIN")]
    [TestCase("pinCode")]
    [TestCase("PINCode")]
    [TestCase("SOFTWAREPIN")]
    [TestCase("softwarepin")]
    [TestCase("pins")]
    [TestCase("clave")]
    [TestCase("clave_tecnica")]
    [TestCase("contrasena")]
    [TestCase("contraseña")]
    [TestCase("Contraseña_SMTP")]
    [TestCase("technical_key")]
    [TestCase("TechnicalKey")]
    [TestCase("key")]
    [TestCase("Key")]
    [TestCase("private_key")]
    [TestCase("encryption_key")]
    [TestCase("certificate_base64")]
    [TestCase("CertificateBase64")]
    [TestCase("smtp_password")]
    [TestCase("SmtpPassword")]
    [TestCase("refresh_token")]
    [TestCase("X-Api-Key")]
    public void A_name_that_names_a_secret_is_secret(string name)
    {
        Assert.Multiple(() =>
        {
            Assert.That(AuditChanges.IsSecret(name), Is.True, name);
            Assert.That(AuditChangesMask.IsSecret(name), Is.True, $"The viewer uses the same rule: {name}");
        });
    }

    [TestCase("revoked_keys")]
    [TestCase("entity_type")]
    [TestCase("key_prefix")]
    [TestCase("keys_count")]
    [TestCase("shipping_address")]
    [TestCase("software_id")]
    [TestCase("business_name")]
    [TestCase("certificate_id")]
    [TestCase("host")]
    [TestCase("from_address")]
    [TestCase("content_type")]
    [TestCase("size")]
    [TestCase("port")]
    public void Other_names_keep_their_value(string name)
    {
        Assert.Multiple(() =>
        {
            Assert.That(AuditChanges.IsSecret(name), Is.False, name);
            Assert.That(AuditChangesMask.IsSecret(name), Is.False, name);
        });
    }

    [Test]
    public void The_new_secret_names_are_masked_on_write_and_on_read_while_changed_flags_stay_readable()
    {
        var changes = new JsonObject
        {
            ["PINCode"] = "1111", ["SOFTWAREPIN"] = "2222", ["clave"] = "3333", ["contrasena"] = "4444",
            ["technical_key"] = "5555", ["pins"] = new JsonArray("6666"), ["key"] = "8888", ["certificate_base64"] = "9999",
            ["Pin"] = "0000", ["technical_key_changed"] = true, ["software_id_changed"] = true, ["password_changed"] = true,
            ["revoked_keys"] = 2, ["entity_type"] = "company",
        };
        const string expected = """
            {"PINCode":"***","SOFTWAREPIN":"***","clave":"***","contrasena":"***","technical_key":"***","pins":"***","key":"***",
             "certificate_base64":"***","Pin":"***","technical_key_changed":true,"software_id_changed":true,"password_changed":true,
             "revoked_keys":2,"entity_type":"company"}
            """;

        var written = AuditChanges.WithoutSecrets(changes);
        var read = AuditChangesMask.Mask(changes.ToJsonString());

        Assert.Multiple(() =>
        {
            Assert.That(JsonNode.DeepEquals(written, JsonNode.Parse(expected)), Is.True, written.ToJsonString());
            Assert.That(JsonNode.DeepEquals(read, JsonNode.Parse(expected)), Is.True, read?.ToJsonString());
        });
    }

    [Test]
    public void Nested_arrays_and_objects_under_a_secret_name_are_masked_whole()
    {
        var masked = AuditChanges.WithoutSecrets(new JsonObject
        {
            ["software"] = new JsonArray(new JsonObject { ["pin"] = "1234", ["PinCipher"] = "c" }),
            ["password"] = new JsonObject { ["value"] = "p" },
            ["tokens"] = new JsonArray("t1"),
            ["pin"] = true,
        });

        Assert.That(masked.ToJsonString(), Is.EqualTo("""{"software":[{"pin":"***","PinCipher":"***"}],"password":"***","tokens":"***","pin":true}"""));
    }
}
