using Fastasys.ApiService.Data;
using Fastasys.Modules.Wear.Persistence;

namespace Fastasys.Tests;

internal sealed class WearTestDatabase(PostgresTestDatabase database) : IAsyncDisposable
{
    internal FastasysDbContext Api { get; } = new(database.Options);
    internal WearDbContext Wear { get; } = new(database.WearOptions);
    internal static async Task<WearTestDatabase> CreateAsync(CancellationToken ct) => new(await PostgresTestDatabase.CreateMigratedAsync(ct));

    public async ValueTask DisposeAsync()
    {
        await Wear.DisposeAsync();
        await Api.DisposeAsync();
        await database.DisposeAsync();
    }
}
