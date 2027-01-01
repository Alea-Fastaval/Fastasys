using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.Modules.Food.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class FoodOwnershipMigrationPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveServingOrderAndHandout()
    {
        const string previousOwnership = "20261228172300_TransferTicketEntitlementsOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var ids = await Identities();
        Assert.Equal(6, ids.Length);
        var date = new DateOnly(2027, 3, 24);
        // The current EF model has columns that do not exist at this historical migration boundary.
        // Seed the legacy shape, then attach the identity for the remaining original rows.
        await db.Database.ExecuteSqlRawAsync(
            """INSERT INTO "FoodTypes" ("Id", "Name", "NameEnglish", "Price", "IsActive", "MealPeriod") VALUES (777, 'Original dish', 'Original dish', 50, true, 'Lunch')""", ct);
        var type = new Fastasys.ApiService.Data.Entities.FoodType { Id = 777, Name = "Original dish", Price = 50, MealPeriod = MealPeriod.Lunch };
        db.Attach(type);
        var serving = new Fastasys.ApiService.Data.Entities.FoodServing { Date = date, MealPeriod = MealPeriod.Lunch, StartsAt = new(12, 0), EndsAt = new(14, 0), FoodTypes = [type] };
        var order = new Fastasys.ApiService.Data.Entities.ParticipantFood { Participant = new Participant { FirstName = "Example" }, FoodType = type, Date = FoodDates.OrderDate(date), Quantity = 2 };
        var handout = new Fastasys.ApiService.Data.Entities.FoodHandout { Id = Guid.NewGuid(), Serving = serving, Order = order, HandedOutAt = DateTime.UtcNow };
        db.Add(handout);
        await db.SaveChangesAsync(ct);
        await using var food = new FoodDbContext(database.FoodOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => food.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await food.Database.MigrateAsync(ct);
        Assert.False(food.Database.HasPendingModelChanges());
        Assert.Equal(ids, await Identities());
        var migratedDish = await food.FoodTypes.AsNoTracking().SingleAsync(ct);
        Assert.True(migratedDish.IsOfferedInSignup);
        Assert.Equal("", migratedDish.DescriptionDanish);
        Assert.Equal("", migratedDish.DescriptionEnglish);
        Assert.Equal(2, await food.ParticipantFoods.Select(row => row.Quantity).SingleAsync(ct));
        Assert.Equal(type.Id, await food.FoodServings.SelectMany(row => row.FoodTypes).Select(row => row.Id).SingleAsync(ct));
        Assert.Equal(handout.Id, await food.FoodHandouts.Select(row => row.Id).SingleAsync(ct));
        await food.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(ids, await Identities());
        Assert.Equal(handout.Id, await food.FoodHandouts.Select(row => row.Id).SingleAsync(ct));

        Task<long[]> Identities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('FoodTypes', 'FoodServings', 'FoodServingTypes', 'ParticipantFoods', 'FoodHandouts', 'FoodOffers') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
