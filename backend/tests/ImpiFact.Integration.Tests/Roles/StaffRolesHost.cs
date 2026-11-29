using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Persistence;
using ImpiFact.Domain.Identity;
using ImpiFact.Infrastructure.Persistence.Seeding;
using ImpiFact.Integration.Tests.Companies;
using ImpiFact.Integration.Tests.DocumentIssue;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImpiFact.Integration.Tests.Roles;

/// <summary>
/// Una base desechable y la API real para las pruebas de los roles de personal (fase 7b, T6, S5.1): la misma API de las
/// pruebas de empresas, sin el límite de inicio de sesión (cada prueba inicia sesión con varios roles) y con el reloj
/// llevado a la hora real, porque los JWT del panel se validan con la hora real.
/// </summary>
[SetUpFixture]
[Category("Integration")]
public sealed class StaffRolesHost
{
    private static TestDatabaseServer? container;
    private static CompanyApiFactory? factory;

    public static CompanyApiFactory Api => factory ?? throw new InvalidOperationException("The staff roles API host is not running.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        container = TestDatabase.CreateServer();
        await container.StartAsync();
        factory = new CompanyApiFactory(container.GetConnectionString(), builder => builder.UseSetting("RateLimit:LoginPerMinute", "10000"));
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        factory.Clock.Advance(now - factory.Clock.UtcNow);

        await using var scope = factory.OpenScope(companyId: null, userId: null, ActorType.System);
        await scope.Db.Database.MigrateAsync();
        await new CatalogSynchronizer(scope.Db).SynchronizeAsync(CancellationToken.None);
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }

        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }
}

/// <summary>Una empresa lista para emitir y las sesiones del panel de su personal, creado por la API de plataforma.</summary>
internal sealed class StaffCompany(Issuer issuer, HttpClient platform) : IDisposable
{
    public const string Password = "Contraseña-Segura-Roles-1";

    public Guid CompanyId => issuer.CompanyId;

    public string Nit => issuer.Nit;

    /// <summary>La API key de la empresa (documents:write, documents:read y config:write), para preparar datos.</summary>
    public HttpClient CompanyKey => issuer.Client;

    public HttpClient Platform { get; } = platform;

    public static async Task<StaffCompany> CreateAsync()
    {
        var (nit, dv) = CompaniesHost.NewNit();
        var issuer = await IssuerSetup.CreateAsync(nit, dv, api: StaffRolesHost.Api);
        var platform = await StaffRolesHost.Api.ClientWithNewKeyAsync(null, ApiScopes.Platform);
        return new StaffCompany(issuer, platform);
    }

    /// <summary>Crea un usuario de la empresa con <paramref name="role"/> por la API de plataforma.</summary>
    public async Task<StaffUser> AddUserAsync(string role)
    {
        var email = $"{role}-{Guid.NewGuid():N}@example.com";
        using var created = await Platform.PostAsJsonAsync(
            "/api/v1/users", new { email, password = Password, name = $"Persona {role}", role, company_id = CompanyId });
        var body = await ReadAsync(created);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created), body.GetRawText());
        return new StaffUser(body.GetProperty("id").GetGuid(), email);
    }

    /// <summary>Un cliente del portal (rol <c>customer</c>): no se crea por la API, así que se guarda directo.</summary>
    public async Task<StaffUser> AddCustomerAsync()
    {
        var email = $"customer-{Guid.NewGuid():N}@example.com";
        var id = Guid.CreateVersion7();
        await using var scope = StaffRolesHost.Api.OpenScope(CompanyId, null, ActorType.System);
        var hash = scope.Services.GetRequiredService<IPasswordHasher>().Hash(Password);
        await scope.Services.GetRequiredService<IUserStore>().AddAsync(
            new NewUser(id, email, hash, "Cliente", null, [], new CompanyMembership(CompanyId, RoleNames.Customer)), CancellationToken.None);
        await scope.Services.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);
        return new StaffUser(id, email);
    }

    /// <summary>Inicia sesión en el panel con la empresa activa y devuelve un cliente con el token de acceso.</summary>
    public async Task<HttpClient> SessionAsync(StaffUser user)
    {
        using var login = await StaffRolesHost.Api.CreateClient().PostAsJsonAsync(
            "/api/v1/auth/login", new { email = user.Email, password = Password, company_id = CompanyId });
        var tokens = await ReadAsync(login);
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK), tokens.GetRawText());
        return StaffRolesHost.Api.ClientWith(tokens.GetProperty("access_token").GetString()!);
    }

    /// <summary>Un usuario nuevo con <paramref name="role"/> y su sesión.</summary>
    public async Task<HttpClient> SessionAsync(string role) => await SessionAsync(await AddUserAsync(role));

    public void Dispose()
    {
        issuer.Dispose();
        Platform.Dispose();
    }

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text.Length == 0 ? "{}" : text);
        return document.RootElement.Clone();
    }

    public static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await ReadAsync(response)).TryGetProperty("code", out var code) ? code.GetString() : null;

    public static byte[] Golden(string family, string name) =>
        File.ReadAllBytes(Path.Combine(GoldenIssueTests.GoldenRoot(), family, name, "input.json"));

    public static async Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string route, byte[] body)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return await client.PostAsync(route, content);
    }

    /// <summary>Una solicitud sin cuerpo útil: la política de autorización responde antes de leerlo.</summary>
    public static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string route) =>
        client.SendAsync(new HttpRequestMessage(method, route) { Content = JsonContent.Create(new { }) });
}

/// <summary>Un usuario creado para la prueba.</summary>
internal sealed record StaffUser(Guid Id, string Email);

/// <summary>Los ids fijos de los roles de personal, para revisar <c>user_companies</c>.</summary>
internal static class StaffRoleIds
{
    public static Guid Of(string role) => PlatformSeed.Roles.Single(candidate => candidate.Name == role).Id;
}
