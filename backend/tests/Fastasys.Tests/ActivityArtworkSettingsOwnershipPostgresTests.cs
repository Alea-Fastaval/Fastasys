using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Artwork;
using Fastasys.ApiService.Modules.Activities.Settings;
using ActivitiesDbContext = Fastasys.Modules.Activities.Persistence.ActivitiesDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class ActivityArtworkSettingsOwnershipPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreservePublicArtworkAndKarmaDefaults()
    {
        const string previousOwnership = "20261228181252_TransferHeroShiftOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var identities = await Identities();
        Assert.Equal(2, identities.Length);
        var activityId = await PostgresTestDatabase.InsertLegacyActivityAsync(db, "Legacy activity", ct);
        var version = Guid.NewGuid();
        db.ActivityArtworks.Add(new ActivityArtwork { ActivityId = activityId, AltText = "Original art", IsPublic = true, Version = version, ContentType = "image/png", Width = 1, Height = 1, Bytes = [1, 2, 3] });
        var settings = await db.ActivitySettings.SingleAsync(ct);
        settings.SmallKarma = 13;
        await db.SaveChangesAsync(ct);
        await using var owner = new ActivitiesDbContext(database.ActivitiesOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        Assert.Equal(identities, await Identities());
        var artwork = new ActivityArtworkOperations(owner);
        Assert.Equal(version, (await artwork.Metadata(activityId, true, ct))!.Version);
        Assert.Equal(new byte[] { 1, 2, 3 }, (await artwork.Content(activityId, true, ct))!.Bytes);
        var karma = new ActivitySettingsOperations(owner);
        Assert.Equal(13, (await karma.ReadDefaults(ct)).SmallKarma);
        await owner.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(version, (await artwork.Metadata(activityId, true, ct))!.Version);
        Assert.Equal(13, (await karma.ReadDefaults(ct)).SmallKarma);

        Task<long[]> Identities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('activity_artwork','activity_settings') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
