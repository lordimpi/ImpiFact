using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Identity;
using ImpiFact.Domain.Platform;
using ImpiFact.Infrastructure.Persistence.Seeding;
using ImpiFact.Integration.Tests.Companies;
using ImpiFact.Integration.Tests.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImpiFact.Integration.Tests.Platform.AuditTrail;

/// <summary>
/// Una base desechable y la API real para las pruebas del rastro de auditoría (fase 7b, T3b, S3.4): la misma API de las
/// pruebas de empresas, sin el límite de inicio de sesión (las pruebas inician muchas sesiones) y con la IP de origen
/// tomada de un encabezado de prueba, para revisar la IP que queda en cada registro.
/// </summary>
[SetUpFixture]
[Category("Integration")]
public sealed class AuditTrailHost
{
    private static TestDatabaseServer? container;
    private static CompanyApiFactory? factory;

    public static CompanyApiFactory Api => factory ?? throw new InvalidOperationException("The audit trail API host is not running.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        container = TestDatabase.CreateServer();
        await container.StartAsync();
        factory = new CompanyApiFactory(container.GetConnectionString(), builder =>
        {
            builder.UseSetting("RateLimit:LoginPerMinute", "10000");
            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, TestRemoteAddress>());
        });
        // Los JWT del panel se validan con la hora real: el reloj fijo de la API se lleva a ahora (en segundos enteros), así
        // las sesiones de las pruebas no nacen vencidas y la fecha de cada registro se sigue pudiendo comparar.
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

/// <summary>Un cliente de la API con su credencial, su IP, su navegador y su correlación, para compararlos con el registro.</summary>
public sealed class AuditClient(HttpClient http, Guid? apiKeyId) : IDisposable
{
    public const string Ip = "203.0.113.9";

    public const string UserAgent = "ImpiFact-Pruebas/7b (auditoria)";

    public HttpClient Http { get; } = http;

    /// <summary>Fila de <c>api_keys</c> de la credencial; nula para una sesión del panel o sin credencial.</summary>
    public Guid? ApiKeyId { get; } = apiKeyId;

    /// <summary>Correlación que manda este cliente en cada solicitud.</summary>
    public string CorrelationId { get; } = "audit-" + Guid.NewGuid().ToString("N");

    public void Dispose() => Http.Dispose();
}

/// <summary>Piezas comunes de las pruebas del rastro de auditoría.</summary>
internal static class Audit
{
    public const string Password = "Contraseña-Segura-Auditoria-1";

    public static CompanyApiFactory Api => AuditTrailHost.Api;

    /// <summary>Un cliente con la IP, el navegador y la correlación de prueba y, si se da, la credencial Bearer.</summary>
    public static AuditClient Client(string? bearer = null, Guid? apiKeyId = null)
    {
        var http = Api.CreateClient();
        var client = new AuditClient(http, apiKeyId);
        http.DefaultRequestHeaders.Add(TestRemoteAddress.HeaderName, AuditClient.Ip);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AuditClient.UserAgent);
        http.DefaultRequestHeaders.Add("X-Correlation-Id", client.CorrelationId);
        if (bearer is not null)
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return client;
    }

    /// <summary>Una API key de plataforma nueva y su cliente.</summary>
    public static async Task<AuditClient> PlatformAsync()
    {
        var generated = Api.Services.GetRequiredService<IApiKeyGenerator>().Generate();
        var key = new ApiKey
        {
            Name = "auditoria", KeyPrefix = generated.DisplayPrefix, KeyHash = generated.Hash, Scopes = ApiScopes.Platform,
        };
        await using (var scope = Api.OpenScope(null, null, ActorType.System))
        {
            scope.Db.Set<ApiKey>().Add(key);
            await scope.Db.SaveChangesAsync();
        }

        return Client(generated.PlainText, key.Id);
    }

    /// <summary>Crea una empresa por la plataforma; devuelve sus datos y un cliente con la API key del alta.</summary>
    public static async Task<(Guid Id, string Nit, string Dv, AuditClient Key)> CompanyAsync(AuditClient platform, string? name = null)
    {
        var (nit, dv) = CompaniesHost.NewNit();
        using var response = await platform.Http.PostAsJsonAsync(
            $"/api/v1/companies/{nit}/{dv}", CompanyApiTests.CompanyBody(nit, businessName: name ?? $"AUDITORIA {nit}"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        using var json = JsonDocument.Parse(body);
        var id = json.RootElement.GetProperty("company").GetProperty("id").GetGuid();
        var keyId = await QueryAsync(db => db.Set<ApiKey>().IgnoreQueryFilters().Where(row => row.CompanyId == id).Select(row => row.Id).SingleAsync());
        return (id, nit, dv, Client(json.RootElement.GetProperty("token").GetString()!, keyId));
    }

    /// <summary>La plataforma crea un usuario de la empresa con ese rol; devuelve su id y su correo.</summary>
    public static async Task<(Guid Id, string Email)> UserAsync(AuditClient platform, Guid companyId, string role = RoleNames.Owner)
    {
        var email = $"auditoria-{Guid.NewGuid():N}@example.com";
        using var response = await platform.Http.PostAsJsonAsync(
            "/api/v1/users", new { email, password = Password, name = "Usuaria Auditoría", role, company_id = companyId });
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), body);
        return (JsonDocument.Parse(body).RootElement.GetProperty("id").GetGuid(), email);
    }

    /// <summary>Inicia sesión y devuelve el cuerpo de la respuesta.</summary>
    public static async Task<JsonElement> LoginAsync(string email, Guid? companyId = null)
    {
        using var client = Client();
        using var response = await client.Http.PostAsJsonAsync("/api/v1/auth/login", new { email, password = Password, company_id = companyId });
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    /// <summary>Un cliente con la sesión del panel de ese usuario en esa empresa.</summary>
    public static async Task<AuditClient> SessionAsync(string email, Guid? companyId = null) =>
        Client((await LoginAsync(email, companyId)).GetProperty("access_token").GetString()!);

    /// <summary>Un dueño nuevo de la empresa con su sesión del panel.</summary>
    public static async Task<(Guid Id, AuditClient Session)> OwnerAsync(AuditClient platform, Guid companyId)
    {
        var (id, email) = await UserAsync(platform, companyId);
        return (id, await SessionAsync(email, companyId));
    }

    /// <summary>Los registros de esa acción sobre esa entidad, del más viejo al más nuevo.</summary>
    public static Task<List<AuditLog>> LogsAsync(string action, string entityId) =>
        QueryAsync(db => db.Set<AuditLog>().AsNoTracking()
            .Where(row => row.Action == action && row.EntityId == entityId)
            .OrderBy(row => row.Id)
            .ToListAsync());

    /// <summary>Los registros que dejó la correlación de un cliente, del más viejo al más nuevo.</summary>
    public static Task<List<AuditLog>> LogsOfAsync(AuditClient client) =>
        QueryAsync(db => db.Set<AuditLog>().AsNoTracking()
            .Where(row => row.CorrelationId == client.CorrelationId)
            .OrderBy(row => row.Id)
            .ToListAsync());

    /// <summary>
    /// Espera a que aparezca el registro de esa acción sobre esa entidad: los que se guardan aparte (inicio de sesión
    /// fallido) los escribe un servicio en segundo plano.
    /// </summary>
    public static async Task<List<AuditLog>> EventuallyAsync(string action, string entityId, int count = 1)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var logs = await LogsAsync(action, entityId);
            if (logs.Count >= count || DateTime.UtcNow > deadline)
            {
                return logs;
            }

            await Task.Delay(50);
        }
    }

    public static async Task<T> QueryAsync<T>(Func<Infrastructure.Persistence.ImpiFactDbContext, Task<T>> query)
    {
        await using var scope = Api.OpenScope(null, null, ActorType.System);
        return await query(scope.Db);
    }

    /// <summary>
    /// Revisa lo que tiene cada registro de una solicitud HTTP: la acción, la entidad, la empresa, el actor, la correlación,
    /// la IP y el navegador del cliente.
    /// </summary>
    public static void AssertLog(
        AuditLog log, string action, string entityType, string entityId, Guid? companyId, ActorKind actor, Guid? actorId, AuditClient client)
    {
        Assert.Multiple(() =>
        {
            Assert.That(log.Action, Is.EqualTo(action));
            Assert.That(log.EntityType, Is.EqualTo(entityType));
            Assert.That(log.EntityId, Is.EqualTo(entityId));
            Assert.That(log.CompanyId, Is.EqualTo(companyId));
            Assert.That(log.ActorType, Is.EqualTo(actor));
            Assert.That(log.ActorId, Is.EqualTo(actorId));
            Assert.That(log.CorrelationId, Is.EqualTo(client.CorrelationId));
            Assert.That(log.Ip, Is.EqualTo(AuditClient.Ip));
            Assert.That(log.UserAgent, Is.EqualTo(AuditClient.UserAgent));
            Assert.That(log.CreatedAt, Is.EqualTo(Api.Clock.UtcNow));
        });
    }

    /// <summary>Los cambios guardados son exactamente esos, sin importar el orden de las llaves (MySQL las ordena).</summary>
    public static void AssertChanges(AuditLog log, string expected) =>
        Assert.That(JsonNode.DeepEquals(log.Changes, JsonNode.Parse(expected)), Is.True, log.Changes?.ToJsonString() ?? "null");

    /// <summary>Ninguna parte del registro guardado (todas sus columnas) contiene esos textos.</summary>
    public static void AssertNoSecret(AuditLog log, params string[] secrets)
    {
        var row = JsonSerializer.Serialize(new
        {
            log.Action, log.EntityType, log.EntityId, log.CorrelationId, log.Ip, log.UserAgent, Changes = log.Changes?.ToJsonString(),
        });
        foreach (var secret in secrets)
        {
            Assert.That(row, Does.Not.Contain(secret), $"The audit row carries a secret: {row}");
        }
    }
}
