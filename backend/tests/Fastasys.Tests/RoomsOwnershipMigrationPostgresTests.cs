using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using RoomsDbContext = Fastasys.Modules.Rooms.Persistence.RoomsDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class RoomsOwnershipMigrationPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveRoomAttributesAttachmentsAndMap()
    {
        const string previousOwnership = "20261228172500_TransferWearOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var identities = await Identities();
        Assert.Equal(6, identities.Length);
        var room = new Room { Name = "Legacy room", Location = "School", Capacity = 42, AllowsSleeping = true, SleepingCapacity = 5, LodgingRoomType = "regular" };
        room.Attributes.Add(new RoomAttributeValue { Definition = new RoomAttributeDefinition { Name = "Chairs", NameKey = "CHAIRS", Type = "integer" }, IntegerValue = 42 });
        db.Rooms.Add(room);
        var map = new VenueRoomMap { Id = "hobro-2026", Version = Guid.NewGuid(), ImageVersion = Guid.NewGuid(), MarkersJson = "[]" };
        db.VenueRoomMaps.Add(map);
        db.VenueRoomMapImages.Add(new VenueRoomMapImage { MapId = map.Id, ContentType = "image/png", Bytes = [4, 5, 6] });
        await db.SaveChangesAsync(ct);
        db.RoomAttachments.Add(new RoomAttachment { Id = Guid.NewGuid(), RoomId = room.Id, FileName = "notes.txt", ContentType = "text/plain", Bytes = [1, 2, 3], Size = 3, UpdatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
        await using var rooms = new RoomsDbContext(database.RoomsOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => rooms.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await rooms.Database.MigrateAsync(ct);
        Assert.False(rooms.Database.HasPendingModelChanges());
        Assert.Equal(identities, await Identities());
        Assert.Equal(5, await rooms.Rooms.Select(row => row.SleepingCapacity).SingleAsync(ct));
        Assert.Equal(42, await rooms.RoomAttributeValues.Select(row => row.IntegerValue).SingleAsync(ct));
        Assert.Equal("Chairs", await rooms.RoomAttributeDefinitions.Select(row => row.Name).SingleAsync(ct));
        Assert.Equal(new byte[] { 1, 2, 3 }, await rooms.RoomAttachments.Select(row => row.Bytes).SingleAsync(ct));
        Assert.Equal(map.Version, await rooms.VenueRoomMaps.Select(row => row.Version).SingleAsync(ct));
        Assert.Equal(new byte[] { 4, 5, 6 }, await rooms.VenueRoomMapImages.Select(row => row.Bytes).SingleAsync(ct));
        await rooms.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(42, await rooms.Rooms.Select(row => row.Capacity).SingleAsync(ct));

        Task<long[]> Identities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('Rooms','RoomAttributeDefinitions','RoomAttributeValues','room_attachments','venue_room_maps','venue_room_map_images') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
