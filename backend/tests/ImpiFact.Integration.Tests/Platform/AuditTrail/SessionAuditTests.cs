using System.Net;
using System.Net.Http.Json;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Identity;
using ImpiFact.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static ImpiFact.Integration.Tests.Platform.AuditTrail.Audit;

namespace ImpiFact.Integration.Tests.Platform.AuditTrail;

/// <summary>
/// The audit trail of the panel sessions (phase 7b, T3b, S3.4): login (successful, and failed only for an existing user,
/// never with the password), logout and the password reset. Each test calls the real endpoint and reads
/// <c>audit_logs</c>.
/// </summary>
[Category("Integration")]
public sealed class SessionAuditTests
{
    [Test]
    public async Task A_successful_login_records_the_user_as_actor_in_the_chosen_company_without_the_password_or_tokens()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (userId, email) = await UserAsync(platform, company.Id);

        using var client = Client();
        using var response = await client.Http.PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password, company_id = company.Id });
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        var logs = await LogsAsync("auth.login_succeeded", userId.ToString());
        Assert.That(logs, Has.Count.EqualTo(1));
        AssertLog(logs[0], "auth.login_succeeded", "user", userId.ToString(), company.Id, ActorKind.User, userId, client);
        Assert.That(logs[0].Changes, Is.Null);
        var tokens = System.Text.Json.JsonDocument.Parse(body).RootElement;
        AssertNoSecret(logs[0], Password, tokens.GetProperty("access_token").GetString()!, tokens.GetProperty("refresh_token").GetString()!);
    }

    [Test]
    public async Task A_wrong_password_of_an_existing_user_records_a_failed_login_with_its_reason_and_never_the_password()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (userId, email) = await UserAsync(platform, company.Id);
        const string wrong = "Clave-Equivocada-987";

        using var client = Client();
        using var response = await client.Http.PostAsJsonAsync("/api/v1/auth/login", new { email, password = wrong });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var logs = await EventuallyAsync("auth.login_failed", userId.ToString());
        Assert.That(logs, Has.Count.EqualTo(1), "The failed login stays although the command answers an error.");
        AssertLog(logs[0], "auth.login_failed", "user", userId.ToString(), null, ActorKind.Anonymous, null, client);
        AssertChanges(logs[0], """{"reason":"invalid_password"}""");
        AssertNoSecret(logs[0], wrong, Password, email);
        Assert.That(await LogsAsync("auth.login_succeeded", userId.ToString()), Is.Empty);
    }

    [Test]
    public async Task A_login_of_a_deactivated_user_is_recorded_as_failed_with_the_inactive_reason()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (userId, email) = await UserAsync(platform, company.Id);
        await QueryAsync(async db =>
        {
            var user = await db.Set<User>().SingleAsync(row => row.Id == userId);
            user.IsActive = false;
            return await db.SaveChangesAsync();
        });

        using var client = Client();
        using var response = await client.Http.PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var logs = await EventuallyAsync("auth.login_failed", userId.ToString());
        Assert.That(logs, Has.Count.EqualTo(1));
        AssertChanges(logs[0], """{"reason":"inactive"}""");
        AssertNoSecret(logs[0], Password);
    }

    [Test]
    public async Task A_login_with_an_unknown_email_or_a_rejected_body_writes_no_audit_row()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (knownId, knownEmail) = await UserAsync(platform, company.Id);

        using var unknown = Client();
        using var unknownResponse = await unknown.Http.PostAsJsonAsync(
            "/api/v1/auth/login", new { email = $"nadie-{Guid.NewGuid():N}@example.com", password = Password });
        using var invalid = Client();
        using var invalidResponse = await invalid.Http.PostAsJsonAsync("/api/v1/auth/login", new { email = knownEmail });
        // The detached logs are written in order: once this later failure is stored, the earlier ones would be too.
        using var later = Client();
        (await later.Http.PostAsJsonAsync("/api/v1/auth/login", new { email = knownEmail, password = "otra-clave-1234" })).Dispose();
        await EventuallyAsync("auth.login_failed", knownId.ToString());

        Assert.Multiple(async () =>
        {
            Assert.That(unknownResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(invalidResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(unknown), Is.Empty, "An email of nobody leaves no row.");
            Assert.That(await LogsOfAsync(invalid), Is.Empty, "A rejected body leaves no row.");
            Assert.That(await LogsOfAsync(later), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task A_logout_that_closes_a_session_records_it_and_an_unknown_token_writes_nothing()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (userId, email) = await UserAsync(platform, company.Id);
        var refreshToken = (await LoginAsync(email)).GetProperty("refresh_token").GetString()!;

        using var client = Client();
        using var response = await client.Http.PostAsJsonAsync("/api/v1/auth/logout", new { refresh_token = refreshToken });
        using var again = Client();
        using var againResponse = await again.Http.PostAsJsonAsync("/api/v1/auth/logout", new { refresh_token = refreshToken });
        using var unknown = Client();
        using var unknownResponse = await unknown.Http.PostAsJsonAsync("/api/v1/auth/logout", new { refresh_token = "desconocido-" + Guid.NewGuid() });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var logs = await LogsAsync("auth.logout", userId.ToString());
        Assert.That(logs, Has.Count.EqualTo(1));
        AssertLog(logs[0], "auth.logout", "user", userId.ToString(), null, ActorKind.User, userId, client);
        Assert.That(logs[0].Changes, Is.Null);
        AssertNoSecret(logs[0], refreshToken);
        Assert.Multiple(async () =>
        {
            Assert.That(againResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(unknownResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await LogsOfAsync(again), Is.Empty, "Closing an already closed session changes nothing.");
            Assert.That(await LogsOfAsync(unknown), Is.Empty);
        });
    }

    [Test]
    public async Task A_completed_password_reset_is_recorded_without_the_token_or_the_password_and_a_rejected_one_is_not()
    {
        using var platform = await PlatformAsync();
        var company = await CompanyAsync(platform);
        var (userId, _) = await UserAsync(platform, company.Id);
        var issued = Audit.Api.Services.GetService<IPasswordResetTokenFactory>()!.Create();
        await QueryAsync(async db =>
        {
            db.Set<PasswordResetToken>().Add(new PasswordResetToken
            {
                UserId = userId, TokenHash = issued.Hash, ExpiresAt = Audit.Api.Clock.UtcNow.AddMinutes(30),
            });
            return await db.SaveChangesAsync();
        });
        const string newPassword = "Nueva-Clave-Auditada-1";

        using var tooShort = Client();
        using var tooShortResponse = await tooShort.Http.PostAsJsonAsync(
            "/api/v1/auth/password-reset/confirm", new { token = issued.Value, new_password = "corta" });
        using var client = Client();
        using var response = await client.Http.PostAsJsonAsync(
            "/api/v1/auth/password-reset/confirm", new { token = issued.Value, new_password = newPassword });
        using var reused = Client();
        using var reusedResponse = await reused.Http.PostAsJsonAsync(
            "/api/v1/auth/password-reset/confirm", new { token = issued.Value, new_password = newPassword });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var logs = await LogsAsync("auth.password_reset", userId.ToString());
        Assert.That(logs, Has.Count.EqualTo(1));
        AssertLog(logs[0], "auth.password_reset", "user", userId.ToString(), null, ActorKind.User, userId, client);
        Assert.That(logs[0].Changes, Is.Null);
        AssertNoSecret(logs[0], issued.Value, issued.Hash, newPassword);
        Assert.Multiple(async () =>
        {
            Assert.That(tooShortResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(reusedResponse.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(await LogsOfAsync(tooShort), Is.Empty);
            Assert.That(await LogsOfAsync(reused), Is.Empty);
        });
    }
}
