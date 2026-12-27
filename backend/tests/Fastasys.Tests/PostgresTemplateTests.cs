using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class PostgresTemplateTests
{
    [PostgresFact]
    public async Task MigratedClonesDoNotShareTestData()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var left = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var leftDb = new FastasysDbContext(left.Options);
        Assert.Empty(await leftDb.Database.GetPendingMigrationsAsync(ct));
        const string roomName = "Isolated fixture room";
        leftDb.Rooms.Add(new Room { Name = roomName });
        await leftDb.SaveChangesAsync(ct);

        await using var right = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var rightDb = new FastasysDbContext(right.Options);
        Assert.Empty(await rightDb.Database.GetPendingMigrationsAsync(ct));
        Assert.True(await leftDb.Rooms.AnyAsync(room => room.Name == roomName, ct));
        Assert.False(await rightDb.Rooms.AnyAsync(room => room.Name == roomName, ct));
    }
}
