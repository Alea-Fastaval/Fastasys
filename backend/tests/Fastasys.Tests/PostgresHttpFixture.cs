using Fastasys.ApiService;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Fastasys.Tests;

// The same migrated database template is reused, while each fixture owns an independent clone.
public sealed class PostgresHttpFixture : IAsyncLifetime
{
    private PostgresTestDatabase? database;
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FASTASYS_TEST_POSTGRES"))) return;
        database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        Factory = new PostgresWebApplicationFactory(database.ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        if (Factory is not null) await Factory.DisposeAsync();
        if (database is not null) await database.DisposeAsync();
    }
}
