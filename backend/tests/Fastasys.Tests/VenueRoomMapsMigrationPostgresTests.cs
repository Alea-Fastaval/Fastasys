using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class VenueRoomMapsMigrationPostgresTests
{
    [PostgresFact]
    public async Task MigrationAddsPrivilegesAndPersistsImageAndMarkerMetadataSeparately()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var testDb = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(testDb.Options);
        await db.Database.MigrateAsync(ct);
        var roomKeys = new[] { "room_view", "room_edit", "room_map_edit" };
        Assert.Equal(3, await db.Privileges.CountAsync(privilege => roomKeys.Contains(privilege.Key), ct));

        const string id = "hobro-2026";
        const string markers = """[{"Id":"Bar","X":0.83,"Y":0.25}]""";
        var imageVersion = Guid.NewGuid();
        var version = Guid.NewGuid();
        var image = TestImages.Png(1, 1);
        db.VenueRoomMaps.Add(new VenueRoomMap { Id = id, Version = version, ImageVersion = imageVersion, MarkersJson = markers });
        db.VenueRoomMapImages.Add(new VenueRoomMapImage { MapId = id, ContentType = "image/png", Bytes = image });
        await db.SaveChangesAsync(ct);

        await using var fresh = new FastasysDbContext(testDb.Options);
        var persisted = await fresh.VenueRoomMaps.SingleAsync(ct);
        Assert.Equal(version, persisted.Version);
        Assert.Equal(imageVersion, persisted.ImageVersion);
        Assert.Equal(markers, persisted.MarkersJson);
        Assert.Equal(image, (await fresh.VenueRoomMapImages.SingleAsync(ct)).Bytes);
    }
}
