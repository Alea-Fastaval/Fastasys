using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Wear.Contracts;
using WearDbContext = Fastasys.Modules.Wear.Persistence.WearDbContext;
using Fastasys.ApiService.Modules.Wear.Distribution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class WearOwnershipMigrationPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveCatalogImageAndIssuedOrder()
    {
        const string previousOwnership = "20261228170340_TransferFoodOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var ids = await Identities();
        Assert.Equal(8, ids.Length);
        var sizes = await db.WearAttributes.Select(a => a.Id).OrderBy(a => a).ToArrayAsync(ct);
        Assert.Equal(Enumerable.Range(1, 19), sizes);
        var type = new WearType { NameDanish = "Original shirt" };
        var order = new ParticipantWearOrder
        {
            Participant = new Participant { FirstName = "Example", CategoryId = ParticipantCategory.ParticipantId },
            WearPrice = new WearPrice { WearType = type, ParticipantCategoryId = ParticipantCategory.ParticipantId, Price = 100 },
            Amount = 2,
            IsReceived = true,
            Attributes = [new ParticipantWearOrderAttribute { AttributeId = 1 }],
        };
        type.VariantAttributes.Add(new WearVariantAttribute { Variant = 0, AttributeId = 1 });
        type.ImageLinks.Add(new WearImageLink { WearImage = new WearImage { FileName = "original.png", ContentType = "image/png", Data = [1, 2, 3] } });
        db.Add(order);
        await db.SaveChangesAsync(ct);
        await using var wear = new WearDbContext(database.WearOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => wear.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await wear.Database.MigrateAsync(ct);
        Assert.False(wear.Database.HasPendingModelChanges());
        Assert.Equal(ids, await Identities());
        Assert.Equal(sizes, await wear.WearAttributes.Select(a => a.Id).OrderBy(a => a).ToArrayAsync(ct));
        Assert.Equal(1, await wear.WearVariantAttributes.Select(a => a.AttributeId).SingleAsync(ct));
        Assert.Equal(new byte[] { 1, 2, 3 }, await wear.WearImages.Select(i => i.Data).SingleAsync(ct));
        Assert.True(await wear.ParticipantWearOrders.Select(o => o.IsReceived).SingleAsync(ct));
        Assert.Equal(1, await wear.ParticipantWearOrderAttributes.Select(a => a.AttributeId).SingleAsync(ct));
        var editor = new WearOrderEditor(wear);
        await editor.SetReceivedAsync(order.Id, false);
        Assert.False(await wear.ParticipantWearOrders.Select(o => o.IsReceived).SingleAsync(ct));
        await editor.SetReceivedAsync(order.Id, true);
        await wear.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(ids, await Identities());
        Assert.True(await wear.ParticipantWearOrders.Select(o => o.IsReceived).SingleAsync(ct));

        Task<long[]> Identities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('wear_types','wear_prices','wear_attributes','wear_variant_attributes','participant_wear_orders','participant_wear_order_attributes','wear_images','wear_image_links') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
