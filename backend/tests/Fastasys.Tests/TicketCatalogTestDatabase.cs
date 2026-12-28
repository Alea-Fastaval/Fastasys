using Fastasys.ApiService.Data;
using Fastasys.Modules.Tickets.Persistence;

namespace Fastasys.Tests;

internal sealed class TicketCatalogTestDatabase(PostgresTestDatabase database) : IAsyncDisposable
{
    internal FastasysDbContext Api { get; } = new(database.Options);
    internal TicketsDbContext Catalog { get; } = new(database.TicketsOptions);

    internal static async Task<TicketCatalogTestDatabase> CreateAsync(CancellationToken ct) => new(await PostgresTestDatabase.CreateMigratedAsync(ct));

    public async ValueTask DisposeAsync()
    {
        await Catalog.DisposeAsync();
        await Api.DisposeAsync();
        await database.DisposeAsync();
    }
}
