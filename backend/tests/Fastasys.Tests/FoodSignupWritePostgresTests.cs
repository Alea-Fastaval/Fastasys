using Microsoft.EntityFrameworkCore.Storage;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class FoodSignupWritePostgresTests
{
    [PostgresFact]
    public async Task ReviewedFoodOrderChangesRetainLegacyAndKeptQuantitiesAndRespectCallerRollback()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        var day = new DateOnly(2027, 3, 24);
        var storedDay = FoodDates.OrderDate(day);
        int participantId, legacyId, keptId, newId;
        await using (var setup = new FastasysDbContext(database.Options))
        {
            var person = new Participant { FirstName = "Synthetic" };
            var legacy = new FoodType { Name = "Historic", Price = 20, IsActive = false };
            var kept = new FoodType { Name = "Breakfast", Price = 30, MealPeriod = MealPeriod.Breakfast };
            var added = new FoodType { Name = "New dinner", Price = 50, MealPeriod = MealPeriod.Dinner };
            setup.AddRange(new ParticipantFood { Participant = person, FoodType = legacy, Quantity = 1, Date = storedDay },
                new ParticipantFood { Participant = person, FoodType = kept, Quantity = 2, Date = storedDay }, added);
            await setup.SaveChangesAsync(ct);
            (participantId, legacyId, keptId, newId) = (person.Id, legacy.Id, kept.Id, added.Id);
        }
        async Task Stage(FastasysDbContext db, IReadOnlyCollection<FoodOrderKey> wanted)
        {
            var reviewed = await db.ParticipantFoods.Include(o => o.FoodType).Where(o => o.ParticipantId == participantId).ToListAsync(ct);
            await ParticipantModuleTestServices.Resolve<IFoodSignupWrites>(db).WriteReviewedOrdersAsync(participantId,
                reviewed.Select(o => new FoodOrderKey(o.FoodTypeId, o.Date)).ToArray(), wanted, db.Database.CurrentTransaction?.GetDbTransaction(), ct);
            await db.SaveChangesAsync(ct);
        }
        await using (var rejected = new FastasysDbContext(database.Options))
        {
            await using var tx = await rejected.Database.BeginTransactionAsync(ct);
            await Stage(rejected, [new(newId, storedDay)]);
            await tx.RollbackAsync(ct);
        }
        await using (var confirmed = new FastasysDbContext(database.Options))
        {
            var facts = ParticipantModuleTestServices.Resolve<IParticipantFoodPriceFacts>(confirmed);
            Assert.Equal(80, MealPriceRules.Food(await facts.ReadPricesAsync(participantId, ct), false));
            await using var transaction = await confirmed.Database.BeginTransactionAsync(ct);
            await Stage(confirmed, [new(keptId, storedDay), new(newId, storedDay), new(newId, storedDay)]);
            await transaction.CommitAsync(ct);
        }
        await using var verify = new FastasysDbContext(database.Options);
        var rows = await verify.ParticipantFoods.AsNoTracking().Where(o => o.ParticipantId == participantId).ToDictionaryAsync(o => o.FoodTypeId, ct);
        Assert.Equal(3, rows.Count);
        Assert.Equal(1, rows[legacyId].Quantity);
        Assert.Equal(2, rows[keptId].Quantity);
        Assert.Equal(1, rows[newId].Quantity);
        Assert.Equal(130, MealPriceRules.Food(await ParticipantModuleTestServices.Resolve<IParticipantFoodPriceFacts>(verify).ReadPricesAsync(participantId, ct), false));
    }
}
