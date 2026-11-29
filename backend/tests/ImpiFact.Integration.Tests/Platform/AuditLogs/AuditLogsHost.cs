using ImpiFact.Application.Abstractions;
using ImpiFact.Infrastructure.Persistence.Seeding;
using ImpiFact.Integration.Tests.Companies;
using Microsoft.EntityFrameworkCore;

namespace ImpiFact.Integration.Tests.Platform.AuditLogs;

/// <summary>
/// Una base desechable y la API real para las pruebas del visor de auditoría (un <c>SetUpFixture</c> de NUnit solo cubre
/// su propio espacio de nombres). Es la misma API de las pruebas de empresas, con su reloj fijo y sus API keys reales.
/// </summary>
[SetUpFixture]
[Category("Integration")]
public sealed class AuditLogsHost
{
    private static TestDatabaseServer? container;
    private static CompanyApiFactory? factory;

    public static CompanyApiFactory Api => factory ?? throw new InvalidOperationException("The audit log API host is not running.");

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        container = TestDatabase.CreateServer();
        await container.StartAsync();
        factory = new CompanyApiFactory(container.GetConnectionString());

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
