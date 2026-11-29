using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Features.Platform.AuditLogs;

namespace ImpiFact.Application.Tests.Auditing;

/// <summary>
/// The rules of the audit trail port (phase 7b, T3b, S3.4): what goes in <c>changes</c> (only the fields that changed,
/// with their new value), the secrets masked on write, the actor taken from the request, and the stable action names.
/// </summary>
public sealed class AuditTrailRulesTests
{
    [Test]
    public void Diff_keeps_only_the_fields_whose_value_changed_with_the_new_value()
    {
        var before = new Dictionary<string, object?>
        {
            ["name"] = "A", ["address"] = "Calle 1", ["ids"] = new[] { 7, 14 }, ["date"] = new DateOnly(2026, 1, 1), ["note"] = null,
        };
        var after = new Dictionary<string, object?>
        {
            ["name"] = "A", ["address"] = "Calle 2", ["ids"] = new[] { 7, 14 }, ["date"] = new DateOnly(2026, 2, 1), ["note"] = "x",
            ["added"] = 3,
        };

        var changes = AuditChanges.Diff(before, after);

        Assert.That(changes!.ToJsonString(), Is.EqualTo("""{"address":"Calle 2","date":"2026-02-01","note":"x","added":3}"""));
    }

    [Test]
    public void Diff_is_null_when_nothing_changed_and_compares_lists_by_content()
    {
        var before = new Dictionary<string, object?> { ["ids"] = new List<int> { 7, 14 }, ["active"] = true };
        var after = new Dictionary<string, object?> { ["ids"] = new[] { 7, 14 }, ["active"] = true };

        Assert.That(AuditChanges.Diff(before, after), Is.Null);
    }

    [Test]
    public void Of_keeps_every_field_including_nulls()
    {
        var changes = AuditChanges.Of(new Dictionary<string, object?> { ["name"] = "ERP", ["scopes"] = new[] { "documents:read" }, ["expires_at"] = null });

        Assert.That(changes.ToJsonString(), Is.EqualTo("""{"name":"ERP","scopes":["documents:read"],"expires_at":null}"""));
    }

    [Test]
    public void Secrets_are_masked_on_write_at_any_depth_but_a_true_or_false_flag_is_kept()
    {
        var changes = JsonNode.Parse("""
            {"pin": "12345", "pin_changed": true, "software": [{"PinCipher": "c1", "url": "u"}], "password": false,
             "api_key": "k", "certificate": {"subject": "CN=A"}, "subject": "CN=A", "revoked_keys": 2}
            """)!.AsObject();

        var cleaned = AuditChanges.WithoutSecrets(changes);

        Assert.Multiple(() =>
        {
            Assert.That(cleaned.ToJsonString(), Is.EqualTo(
                """{"pin":"***","pin_changed":true,"software":[{"PinCipher":"***","url":"u"}],"password":false,"api_key":"***","certificate":"***","subject":"CN=A","revoked_keys":2}"""));
            Assert.That(changes["pin"]!.GetValue<string>(), Is.EqualTo("12345"), "The input is left untouched.");
        });
    }

    [Test]
    public void The_viewer_mask_also_lets_a_flag_through_and_still_masks_a_secret_value()
    {
        var masked = AuditChangesMask.Mask("""{"pin_changed": true, "technical_key_changed": true, "pin": 12345, "token": null}""");

        Assert.That(masked!.ToJsonString(), Is.EqualTo("""{"pin_changed":true,"technical_key_changed":true,"pin":"***","token":"***"}"""));
    }

    [TestCase(ActorType.User, ActorType.User, true, false)]
    [TestCase(ActorType.ApiKey, ActorType.ApiKey, false, true)]
    [TestCase(ActorType.Platform, ActorType.Platform, false, true)]
    [TestCase(ActorType.System, ActorType.System, false, false)]
    [TestCase(ActorType.Anonymous, ActorType.Anonymous, false, false)]
    public void The_actor_comes_from_the_request_with_the_user_or_the_api_key_id(ActorType actor, ActorType expected, bool userId, bool keyId)
    {
        var user = Guid.NewGuid();
        var key = Guid.NewGuid();
        var tenant = new Tenant { Actor = actor, UserId = actor == ActorType.User ? user : null };

        var resolved = AuditActors.Resolve(null, tenant, new Origin { ApiKeyId = actor == ActorType.User ? null : key });

        Assert.That(resolved, Is.EqualTo(new AuditActor(expected, userId ? user : keyId ? key : null)));
    }

    [Test]
    public void An_actor_given_by_the_use_case_wins_over_the_request()
    {
        var user = Guid.NewGuid();

        var resolved = AuditActors.Resolve(new AuditActor(ActorType.User, user), new Tenant { Actor = ActorType.Anonymous }, new Origin());

        Assert.That(resolved, Is.EqualTo(new AuditActor(ActorType.User, user)));
    }

    [Test]
    public void Action_names_are_unique_lowercase_with_a_module_dot_and_underscores()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AuditActions.All, Is.Unique);
            Assert.That(AuditActions.All, Has.Count.EqualTo(23));
            foreach (var action in AuditActions.All)
            {
                Assert.That(Regex.IsMatch(action, "^[a-z]+(_[a-z]+)*\\.[a-z]+(_[a-z]+)*$"), Is.True, action);
            }
        });
    }

    private sealed class Tenant : ITenantContext
    {
        public Guid? CompanyId { get; init; }

        public Guid? UserId { get; init; }

        public ActorType Actor { get; init; }

        public IReadOnlySet<string> Scopes { get; init; } = new HashSet<string>();
    }

    private sealed class Origin : IRequestOrigin
    {
        public string? CorrelationId { get; init; }

        public string? Ip { get; init; }

        public string? UserAgent { get; init; }

        public Guid? ApiKeyId { get; init; }
    }
}
