using Fastasys.Persistence;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class OptimisticSavePostgresTests
{
    [PostgresFact]
    public async Task SavePolicyRejectsStaleWritesAndOnlyOptedInUniqueViolationsWithoutCommittingCallerTransaction()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var owner = new FastasysDbContext(database.Options);
        var map = new VenueRoomMap { Id = "optimistic-save", Version = Guid.NewGuid() };
        owner.VenueRoomMaps.Add(map);
        Assert.True(await owner.TrySaveOptimisticAsync(ct));

        await using var stale = new FastasysDbContext(database.Options);
        var old = await stale.VenueRoomMaps.SingleAsync(row => row.Id == map.Id, ct);
        map.Version = Guid.NewGuid();
        Assert.True(await owner.TrySaveOptimisticAsync(ct));
        old.Version = Guid.NewGuid();
        Assert.False(await stale.TrySaveOptimisticAsync(ct));

        await using var strict = new FastasysDbContext(database.Options);
        strict.VenueRoomMaps.Add(new VenueRoomMap { Id = map.Id, Version = Guid.NewGuid() });
        await Assert.ThrowsAsync<DbUpdateException>(() => strict.TrySaveOptimisticAsync(ct));

        await using var lenient = new FastasysDbContext(database.Options);
        lenient.VenueRoomMaps.Add(new VenueRoomMap { Id = map.Id, Version = Guid.NewGuid() });
        Assert.False(await lenient.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true));

        await using var pending = new FastasysDbContext(database.Options);
        await using var transaction = await pending.Database.BeginTransactionAsync(ct);
        pending.VenueRoomMaps.Add(new VenueRoomMap { Id = "rolled-back", Version = Guid.NewGuid() });
        Assert.True(await pending.TrySaveOptimisticAsync(ct));
        await transaction.RollbackAsync(ct);

        await using var reader = new FastasysDbContext(database.Options);
        Assert.Equal(map.Version, (await reader.VenueRoomMaps.SingleAsync(row => row.Id == map.Id, ct)).Version);
        Assert.False(await reader.VenueRoomMaps.AnyAsync(row => row.Id == "rolled-back", ct));
    }
}
