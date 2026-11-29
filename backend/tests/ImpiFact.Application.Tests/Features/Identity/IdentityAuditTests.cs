using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Features.Identity;
using ImpiFact.Application.Features.Identity.Sessions;
using ImpiFact.Application.Features.Identity.Users;
using ImpiFact.Application.Tests.Auditing;

namespace ImpiFact.Application.Tests.Features.Identity;

/// <summary>
/// What the identity use cases give to the audit trail (phase 7b, T3b, S3.4): a successful login inside the transaction,
/// a failed one detached and only for an existing user, and one row per kind of membership change.
/// </summary>
public sealed class IdentityAuditTests
{
    private const string Password = "Secreta-123";

    private FakeClock _clock = null!;
    private FakeUserStore _users = null!;
    private FakeRefreshTokenStore _refreshStore = null!;
    private FakeAuditTrail _audit = null!;

    [SetUp]
    public void CreateFakes()
    {
        _clock = new FakeClock();
        _users = new FakeUserStore();
        _refreshStore = new FakeRefreshTokenStore();
        _audit = new FakeAuditTrail();
    }

    [Test]
    public async Task A_successful_login_is_recorded_in_the_transaction_with_the_user_as_actor_and_the_active_company()
    {
        var companyId = Guid.CreateVersion7();
        var user = _users.AddUser("ana@example.com");
        _users.Join(user.Id, companyId, "owner");

        var result = await Login("ana@example.com", Password);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(_audit.Detached, Is.Empty);
            Assert.That(_audit.Recorded, Is.EqualTo(new[]
            {
                new AuditEntry(AuditActions.LoginSucceeded, AuditEntityTypes.User, user.Id.ToString(), companyId)
                {
                    Actor = new AuditActor(ActorType.User, user.Id),
                },
            }));
        });
    }

    [TestCase("hash:Secreta-123", true, null, "otra-clave", "invalid_password")]
    [TestCase("hash:Secreta-123", false, null, Password, "inactive")]
    [TestCase("hash:Secreta-123", true, 10, Password, "locked_out")]
    public async Task A_refused_existing_user_is_recorded_detached_with_the_reason_and_without_the_password(
        string hash, bool isActive, int? lockedMinutes, string password, string reason)
    {
        var user = _users.AddUser("ana@example.com", hash, isActive, lockedMinutes is { } minutes ? _clock.UtcNow.AddMinutes(minutes) : null);

        var result = await Login("ana@example.com", password);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.EqualTo(IdentityErrors.InvalidCredentials));
            Assert.That(_audit.Recorded, Is.Empty);
            Assert.That(_audit.Detached, Has.Count.EqualTo(1));
            var entry = _audit.Detached[0];
            Assert.That((entry.Action, entry.EntityType, entry.EntityId, entry.CompanyId, entry.Actor),
                Is.EqualTo((AuditActions.LoginFailed, AuditEntityTypes.User, user.Id.ToString(), (Guid?)null, (AuditActor?)null)));
            Assert.That(entry.Changes!.ToJsonString(), Is.EqualTo($$"""{"reason":"{{reason}}"}"""));
        });
    }

    [Test]
    public async Task An_unknown_email_and_a_refused_company_leave_no_record()
    {
        _users.AddUser("ana@example.com");

        var unknown = await Login("nadie@example.com", Password);
        var foreign = await Login("ana@example.com", Password, Guid.CreateVersion7());

        Assert.Multiple(() =>
        {
            Assert.That(unknown.Error, Is.EqualTo(IdentityErrors.InvalidCredentials));
            Assert.That(foreign.Error, Is.EqualTo(IdentityErrors.CompanyNotAllowed));
            Assert.That(_audit.Recorded, Is.Empty);
            Assert.That(_audit.Detached, Is.Empty);
        });
    }

    [TestCase("seller", true, "owner", true, new[] { "user.role_changed" })]
    [TestCase("owner", false, "owner", true, new[] { "user.deactivated" })]
    [TestCase("owner", true, "owner", false, new[] { "user.reactivated" })]
    [TestCase("owner", true, "seller", false, new[] { "user.role_changed", "user.reactivated" })]
    [TestCase("owner", true, "owner", true, new string[0])]
    public void A_membership_change_gives_one_entry_per_kind_of_change(
        string role, bool isActive, string currentRole, bool currentlyActive, string[] actions)
    {
        var companyId = Guid.CreateVersion7();
        var target = new CompanyMember(Guid.CreateVersion7(), "a@b.co", "Ana", null, currentRole, currentlyActive);

        var entries = CompanyUserRules.AuditEntries(companyId, target, role, isActive).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(entries.Select(entry => entry.Action), Is.EqualTo(actions));
            Assert.That(entries.Select(entry => (entry.EntityType, entry.EntityId, entry.CompanyId)),
                Is.All.EqualTo((AuditEntityTypes.User, target.UserId.ToString(), (Guid?)companyId)));
        });
    }

    private Task<Abstractions.Results.Result<SessionTokens>> Login(string email, string password, Guid? companyId = null) =>
        new LoginHandler(_users, new FakePasswordHasher(), _clock, new FakeAccessTokenIssuer(_clock), new FakeRefreshTokenFactory(_clock), _refreshStore, _audit)
            .HandleAsync(new LoginCommand(email, password, companyId, null, null), CancellationToken.None);
}
