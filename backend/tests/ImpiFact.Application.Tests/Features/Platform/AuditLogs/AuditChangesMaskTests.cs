using System.Text.Json.Nodes;
using ImpiFact.Application.Features.Platform.AuditLogs;

namespace ImpiFact.Application.Tests.Features.Platform.AuditLogs;

/// <summary>
/// The audit viewer never shows a secret (phase 7b, T3, S3.3): whatever the writer stored, a key that names a secret
/// has its value replaced by «***» when the log is read, at any depth.
/// </summary>
public sealed class AuditChangesMaskTests
{
    [TestCase("PinCipher")]
    [TestCase("pin_cipher")]
    [TestCase("pin")]
    [TestCase("SoftwarePin")]
    [TestCase("PasswordHash")]
    [TestCase("password")]
    [TestCase("CertificatePassword")]
    [TestCase("certificate")]
    [TestCase("CertificateBytes")]
    [TestCase("pfx")]
    [TestCase("KeyHash")]
    [TestCase("api_key")]
    [TestCase("RefreshToken")]
    [TestCase("reset_token")]
    [TestCase("access_token")]
    [TestCase("ClientSecret")]
    [TestCase("SmtpPasswordCipher")]
    [TestCase("private_key")]
    [TestCase("Authorization")]
    public void A_key_that_names_a_secret_is_masked(string key)
    {
        var masked = AuditChangesMask.Mask($$$"""{"{{{key}}}": {"old": "a", "new": "b"}}""");

        Assert.That(masked!.ToJsonString(), Is.EqualTo($$$"""{"{{{key}}}":"***"}"""));
    }

    [TestCase("Name")]
    [TestCase("business_name")]
    [TestCase("certificate_id")]
    [TestCase("certificate_days_left")]
    [TestCase("key_prefix")]
    [TestCase("shipping_address")]
    [TestCase("IsActive")]
    [TestCase("software_id")]
    public void Any_other_key_keeps_its_value(string key)
    {
        var masked = AuditChangesMask.Mask($$$"""{"{{{key}}}": {"old": "a", "new": "b"}}""");

        Assert.That(masked!.ToJsonString(), Is.EqualTo($$$"""{"{{{key}}}":{"old":"a","new":"b"}}"""));
    }

    [Test]
    public void Secrets_inside_nested_objects_and_arrays_are_masked_too()
    {
        var masked = AuditChangesMask.Mask("""
            {"software": {"id": "abc", "PinCipher": "c1"}, "users": [{"email": "a@b.co", "PasswordHash": "h"}], "count": 2}
            """);

        Assert.That(masked!.ToJsonString(), Is.EqualTo(
            """{"software":{"id":"abc","PinCipher":"***"},"users":[{"email":"a@b.co","PasswordHash":"***"}],"count":2}"""));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not json")]
    [TestCase("[1, 2]")]
    [TestCase("\"text\"")]
    public void Missing_or_unreadable_changes_come_out_null(string? json) =>
        Assert.That(AuditChangesMask.Mask(json), Is.Null);

    [Test]
    public void A_null_value_under_a_secret_key_is_masked_as_well()
    {
        var masked = AuditChangesMask.Mask("""{"token": null}""");

        Assert.That(masked!["token"]!.GetValue<string>(), Is.EqualTo("***"));
    }

    [Test]
    public void The_mask_leaves_the_input_untouched()
    {
        var original = JsonNode.Parse("""{"password": "x"}""")!.AsObject();

        var masked = AuditChangesMask.Mask(original);

        Assert.Multiple(() =>
        {
            Assert.That(masked!["password"]!.GetValue<string>(), Is.EqualTo("***"));
            Assert.That(original["password"]!.GetValue<string>(), Is.EqualTo("x"));
        });
    }
}
