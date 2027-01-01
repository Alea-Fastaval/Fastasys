using Microsoft.EntityFrameworkCore.Storage;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class WearSignupWritePostgresTests
{
    [PostgresFact]
    public async Task ReviewedReplacementPreservesIssuedVariantAndPriceAndRespectsCallerRollback()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        int participantId, keptId, priceId, sizeId, colorId;
        await using (var setup = new FastasysDbContext(database.Options))
        {
            var person = new Participant { FirstName = "Synthetic" };
            var price = new WearPrice
            {
                WearType = new WearType { NameDanish = "Prøvetrøje" },
                ParticipantCategoryId = ParticipantCategory.ParticipantId,
                Price = 125,
            };
            var size = new WearAttribute { Kind = WearAttributeKind.Size, NameDanish = "Prøve M" };
            var color = new WearAttribute { Kind = WearAttributeKind.Color, NameDanish = "Grøn" };
            var kept = new ParticipantWearOrder { Participant = person, WearPrice = price, Amount = 2, IsReceived = true };
            kept.Attributes.Add(new ParticipantWearOrderAttribute { Attribute = size });
            kept.Attributes.Add(new ParticipantWearOrderAttribute { Attribute = color });
            setup.AddRange(kept, new ParticipantWearOrder { Participant = person, WearPrice = price, Amount = 1 });
            await setup.SaveChangesAsync(ct);
            (participantId, keptId, priceId, sizeId, colorId) = (person.Id, kept.Id, price.Id, size.Id, color.Id);
        }

        async Task Stage(FastasysDbContext db, IReadOnlyList<PlannedWearOrder> wanted)
        {
            var reviewed = await db.ParticipantWearOrders.Include(o => o.Attributes)
                .Where(o => o.ParticipantId == participantId).ToListAsync(ct);
            await ParticipantModuleTestServices.Resolve<IWearSignupWrites>(db)
                .WriteReviewedOrdersAsync(participantId, reviewed.Select(o => o.Id).ToArray(), wanted, db.Database.CurrentTransaction?.GetDbTransaction(), ct);
            await db.SaveChangesAsync(ct);
        }

        await using (var rejected = new FastasysDbContext(database.Options))
        {
            await using var tx = await rejected.Database.BeginTransactionAsync(ct);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Stage(rejected, []));
            await tx.RollbackAsync(ct);
        }
        await using (var confirmed = new FastasysDbContext(database.Options))
        {
            var facts = ParticipantModuleTestServices.Resolve<IWearOrderFacts>(confirmed);
            Assert.Equal(375, await facts.ReadChargeAsync(participantId));
            await using var tx = await confirmed.Database.BeginTransactionAsync(ct);
            await Stage(confirmed, [new(priceId, 2, [colorId, sizeId], keptId), new(priceId, 3, [sizeId])]);
            await tx.CommitAsync(ct);
        }
        await using var verify = new FastasysDbContext(database.Options);
        var rows = await verify.ParticipantWearOrders.AsNoTracking().Include(o => o.Attributes)
            .Where(o => o.ParticipantId == participantId).OrderBy(o => o.Id).ToListAsync(ct);
        Assert.Equal(2, rows.Count);
        Assert.Equal(keptId, rows[0].Id);
        Assert.Equal(priceId, rows[0].WearPriceId);
        Assert.True(rows[0].IsReceived);
        Assert.Equal(new[] { colorId, sizeId }.Order(), rows[0].Attributes.Select(a => a.AttributeId).Order());
        Assert.False(rows[1].IsReceived);
        Assert.Equal(3, rows[1].Amount);
        Assert.Equal(625, await ParticipantModuleTestServices.Resolve<IWearOrderFacts>(verify).ReadChargeAsync(participantId));
    }
}
