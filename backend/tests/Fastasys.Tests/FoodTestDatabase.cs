using Fastasys.ApiService.Data;
using Fastasys.Modules.Food.Persistence;

namespace Fastasys.Tests;

internal sealed class FoodTestDatabase(PostgresTestDatabase database) : IAsyncDisposable
{
    internal FastasysDbContext Api { get; } = new(database.Options);
    internal FoodDbContext Food { get; } = new(database.FoodOptions);
    internal static async Task<FoodTestDatabase> CreateAsync(CancellationToken ct) => new(await PostgresTestDatabase.CreateMigratedAsync(ct));

    public async ValueTask DisposeAsync()
    {
        await Food.DisposeAsync();
        await Api.DisposeAsync();
        await database.DisposeAsync();
    }
}
