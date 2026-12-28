using System.Net.Http.Json;
using System.Net;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Domain;
using Fastasys.ApiService.Modules.Food.Orders;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fastasys.Tests;

// Pins the Mad part of the previous system's "Rediger indgang, mad og wear" page (deltager/updatemadwear,
// ParticipantModel::handleFoodUpdate), ported on 2026-12-13 onto main's food orders: "Tilføj" adds a dish on a day,
// each row has its portions (agreed 2026-12-13), "Slet" removes a row, and "Opdater" replaces the list. Kept orders
// keep their handouts (the previous system's delete and re-insert reset "Udleveret"), and handed-out or offered portions can't be
// taken away (main's rule).
public class ParticipantFoodTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Day(int day) => new(2027, 3, day);

    private static DateTime OrderDate(int day) => new(2027, 3, day, 0, 0, 0, DateTimeKind.Utc);

    // Dishes: 10 Morgenmad (Thursday breakfast), 11 Lasagne and 12 Grøntsagslasagne (Thursday dinner), 13 Aftensmad
    // (Wednesday dinner), 14 Gammel ret (deleted, still on Thursday's dinner), 15 Sandwich (Friday lunch)
    private const int Breakfast = 10;
    private const int Lasagne = 11;
    private const int VegetableLasagne = 12;
    private const int WednesdayDinner = 13;
    private const int Deleted = 14;
    private const int Sandwich = 15;

    private static ParticipantFoodController Food(FoodTestDatabase database) =>
        new(database.Api, new ReplaceParticipantOrders(database.Food), ParticipantModuleTestServices.Resolve<IParticipantEligibility>(database.Api), NullLogger<ParticipantFoodController>.Instance);

    private static T Value<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<ObjectResult>(result.Result).Value);

    // Participant 1 has Thursday's Lasagne (3 portions: 2 handed out, 1 handout undone), Thursday's breakfast (1
    // portion, offered on the marketplace), Wednesday's dinner (1 portion) and Thursday's Grøntsagslasagne with 0
    // portions. Participant 2 (annulled) has Wednesday's dinner.
    private static async Task SeedAsync(FastasysDbContext db)
    {
        db.Participants.AddRange(
            new Participant
            {
                Id = 1,
                FirstName = "Deltager",
                LastName = "1",
            },
            new Participant
            {
                Id = 2,
                FirstName = "Deltager",
                LastName = "2",
                IsAnnulled = true,
            }
        );
        var types = new Dictionary<int, FoodType>
        {
            [Breakfast] = Dish(Breakfast, "Morgenmad", MealPeriod.Breakfast, FoodDiet.Standard),
            [Lasagne] = Dish(Lasagne, "Lasagne", MealPeriod.Dinner, FoodDiet.Standard),
            [VegetableLasagne] = Dish(VegetableLasagne, "Grøntsagslasagne", MealPeriod.Dinner, FoodDiet.Vegetarian),
            [WednesdayDinner] = Dish(WednesdayDinner, "Aftensmad", MealPeriod.Dinner, null),
            [Deleted] = Dish(Deleted, "Gammel ret", MealPeriod.Dinner, FoodDiet.Standard, isActive: false),
            [Sandwich] = Dish(Sandwich, "Sandwich", MealPeriod.Lunch, FoodDiet.Vegan),
        };
        db.FoodTypes.AddRange(types.Values);
        db.FoodServings.AddRange(
            Serving(1, 24, MealPeriod.Dinner, 17, types[WednesdayDinner]),
            Serving(2, 25, MealPeriod.Breakfast, 8, types[Breakfast]),
            Serving(3, 25, MealPeriod.Dinner, 17, types[Lasagne], types[VegetableLasagne], types[Deleted]),
            Serving(4, 26, MealPeriod.Lunch, 12, types[Sandwich])
        );
        db.ParticipantFoods.AddRange(
            Order(1, Lasagne, 25, 3),
            Order(1, Breakfast, 25, 1),
            Order(1, WednesdayDinner, 24, 1),
            Order(1, VegetableLasagne, 25, 0),
            Order(2, WednesdayDinner, 24, 1)
        );
        db.FoodHandouts.AddRange(
            Handout(3, Lasagne, 25, undone: false),
            Handout(3, Lasagne, 25, undone: false),
            Handout(3, Lasagne, 25, undone: true)
        );
        db.FoodOffers.Add(
            new FoodOffer
            {
                Id = Guid.NewGuid(),
                ServingId = 2,
                ParticipantId = 1,
                FoodTypeId = Breakfast,
                OrderDate = OrderDate(25),
                OfferedAt = DateTime.UtcNow,
            }
        );
        // A closed offer doesn't count
        db.FoodOffers.Add(
            new FoodOffer
            {
                Id = Guid.NewGuid(),
                ServingId = 3,
                ParticipantId = 1,
                FoodTypeId = Lasagne,
                OrderDate = OrderDate(25),
                OfferedAt = DateTime.UtcNow,
                ClosedAt = DateTime.UtcNow,
            }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        static FoodType Dish(int id, string name, MealPeriod period, FoodDiet? diet, bool isActive = true) =>
            new()
            {
                Id = id,
                Name = name,
                NameEnglish = name + " (en)",
                Price = 50,
                MealPeriod = period,
                Diet = diet,
                IsActive = isActive,
            };

        static FoodServing Serving(int id, int day, MealPeriod period, int hour, params FoodType[] dishes) =>
            new()
            {
                Id = id,
                Date = Day(day),
                MealPeriod = period,
                StartsAt = new TimeOnly(hour, 0),
                EndsAt = new TimeOnly(hour + 2, 0),
                FoodTypes = dishes.ToList(),
            };

        static ParticipantFood Order(int participantId, int foodTypeId, int day, int quantity) =>
            new()
            {
                ParticipantId = participantId,
                FoodTypeId = foodTypeId,
                Date = OrderDate(day),
                Quantity = quantity,
            };

        static FoodHandout Handout(int servingId, int foodTypeId, int day, bool undone) =>
            new()
            {
                Id = Guid.NewGuid(),
                ServingId = servingId,
                ParticipantId = 1,
                FoodTypeId = foodTypeId,
                OrderDate = OrderDate(day),
                HandedOutAt = DateTime.UtcNow,
                UndoneAt = undone ? DateTime.UtcNow : null,
            };
    }

    private static ParticipantFoodOrderFieldsDto Wanted(int foodTypeId, int day, int quantity) =>
        new(foodTypeId, Day(day), quantity);

    private static async Task<Dictionary<(int, int, DateTime), int>> QuantitiesAsync(FastasysDbContext db) =>
        await db
            .ParticipantFoods.AsNoTracking()
            .ToDictionaryAsync(o => (o.ParticipantId, o.FoodTypeId, o.Date), o => o.Quantity, Ct);

    [PostgresFact]
    public async Task Get_ListsTheOrdersWithPortionsByDayAndMeal_AndTheDishesServedByDayAndTime()
    {
        await using var database = await FoodTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db);

        var page = Value(await Food(database).Get(1, Ct));

        // The order with 0 portions isn't listed; an undone handout and a closed offer don't count as allocated
        Assert.Equal(
            [
                new ParticipantFoodOrderDto(
                    WednesdayDinner,
                    Day(24),
                    "Aftensmad",
                    "Aftensmad (en)",
                    MealPeriod.Dinner,
                    null,
                    1,
                    0
                ),
                new ParticipantFoodOrderDto(
                    Breakfast,
                    Day(25),
                    "Morgenmad",
                    "Morgenmad (en)",
                    MealPeriod.Breakfast,
                    FoodDiet.Standard,
                    1,
                    1
                ),
                new ParticipantFoodOrderDto(
                    Lasagne,
                    Day(25),
                    "Lasagne",
                    "Lasagne (en)",
                    MealPeriod.Dinner,
                    FoodDiet.Standard,
                    3,
                    2
                ),
            ],
            page.Orders
        );
        // A deleted dish isn't offered
        Assert.Equal(
            [
                (WednesdayDinner, Day(24)),
                (Breakfast, Day(25)),
                (VegetableLasagne, Day(25)),
                (Lasagne, Day(25)),
                (Sandwich, Day(26)),
            ],
            page.Choices.Select(c => (c.FoodTypeId, c.Date))
        );
        Assert.Equal(
            new ParticipantFoodChoiceDto(
                Sandwich,
                Day(26),
                "Sandwich",
                "Sandwich (en)",
                MealPeriod.Lunch,
                FoodDiet.Vegan
            ),
            page.Choices[^1]
        );
    }

    [PostgresFact]
    public async Task Get_UnknownParticipant_IsNotFound()
    {
        await using var database = await FoodTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db);

        Assert.IsType<NotFoundObjectResult>((await Food(database).Get(99, Ct)).Result);
    }

    [PostgresFact]
    public async Task Update_ReplacesTheOrders_KeepsHandouts_AndLeavesOutOrdersWithZeroPortions()
    {
        await using var database = await FoodTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db);

        var result = await Food(database)
            .Update(
                1,
                new UpdateParticipantFoodDto(
                    [
                        // Kept, with more portions
                        Wanted(Lasagne, 25, 4),
                        // Kept as it is
                        Wanted(Breakfast, 25, 1),
                        // Had 0 portions; added again
                        Wanted(VegetableLasagne, 25, 1),
                        // New
                        Wanted(Sandwich, 26, 2),
                        // Wednesday's dinner is left out ("Slet")
                    ]
                ),
                Ct
            );

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(
            new Dictionary<(int, int, DateTime), int>
            {
                [(1, Lasagne, OrderDate(25))] = 4,
                [(1, Breakfast, OrderDate(25))] = 1,
                [(1, VegetableLasagne, OrderDate(25))] = 1,
                [(1, Sandwich, OrderDate(26))] = 2,
                // Main's food page also sets a removed order to 0 portions rather than deleting it
                [(1, WednesdayDinner, OrderDate(24))] = 0,
                // Another participant's order is untouched
                [(2, WednesdayDinner, OrderDate(24))] = 1,
            },
            await QuantitiesAsync(db)
        );
        // The handouts and the offer are still there ("Udleveret" isn't reset, unlike the previous system)
        Assert.Equal(3, await db.FoodHandouts.CountAsync(Ct));
        Assert.Equal(2, await db.FoodOffers.CountAsync(Ct));
    }

    [PostgresFact]
    public async Task Update_AnEmptyList_RefusesWhilePortionsAreHandedOutOrOffered()
    {
        await using var database = await FoodTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db);
        var before = await QuantitiesAsync(db);

        var result = await Food(database).Update(1, new UpdateParticipantFoodDto(null), Ct);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(before, await QuantitiesAsync(db));
    }

    [PostgresTheory]
    // Lasagne has 2 portions handed out
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task Update_CantSetPortionsBelowWhatIsHandedOutOrOffered(int lasagnePortions, bool isAllowed)
    {
        await using var database = await FoodTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db);

        var result = await Food(database)
            .Update(
                1,
                new UpdateParticipantFoodDto([Wanted(Lasagne, 25, lasagnePortions), Wanted(Breakfast, 25, 1)]),
                Ct
            );

        if (isAllowed)
        {
            Assert.IsType<NoContentResult>(result);
        }
        else
        {
            var conflict = Assert.IsType<ConflictObjectResult>(result);
            Assert.Contains("orderAlreadyAllocated", conflict.Value!.ToString());
        }

        Assert.Equal(isAllowed ? 2 : 3, (await QuantitiesAsync(db))[(1, Lasagne, OrderDate(25))]);
    }

    [PostgresFact]
    public async Task Update_ADishNotServedThatDay_IsRefusedAndNothingIsWritten()
    {
        await using var database = await FoodTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db);
        var before = await QuantitiesAsync(db);

        var result = await Food(database)
            .Update(
                1,
                new UpdateParticipantFoodDto(
                    [Wanted(Lasagne, 25, 3), Wanted(Breakfast, 25, 1), Wanted(Lasagne, 24, 1)]
                ),
                Ct
            );

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("invalidOrder", badRequest.Value!.ToString());
        Assert.Equal(before, await QuantitiesAsync(db));
    }

    [PostgresFact]
    public async Task Update_AnAnnulledParticipantsFood_CanBeChanged()
    {
        // Main's food page refuses annulled participants; the previous system's edit page, and this page's tickets and wear, don't
        await using var database = await FoodTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db);

        var result = await Food(database).Update(2, new UpdateParticipantFoodDto([Wanted(Sandwich, 26, 1)]), Ct);

        Assert.IsType<NoContentResult>(result);
        var quantities = await QuantitiesAsync(db);
        Assert.Equal(0, quantities[(2, WednesdayDinner, OrderDate(24))]);
        Assert.Equal(1, quantities[(2, Sandwich, OrderDate(26))]);
    }

    [PostgresFact]
    public async Task Update_UnknownParticipant_IsNotFound()
    {
        await using var database = await FoodTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        await SeedAsync(db);

        Assert.IsType<NotFoundObjectResult>(await Food(database).Update(99, new UpdateParticipantFoodDto([]), Ct));
    }

    private static readonly Dictionary<(int, DateOnly), FoodOrderRules.CurrentOrder> Current = new()
    {
        [(Lasagne, Day(25))] = new(3, 2),
        [(Breakfast, Day(25))] = new(1, 0),
        [(VegetableLasagne, Day(25))] = new(0, 0),
        // A dish that isn't served any more, still ordered
        [(Deleted, Day(25))] = new(1, 0),
    };

    private static readonly HashSet<(int, DateOnly)> Choices =
    [
        (Lasagne, Day(25)),
        (VegetableLasagne, Day(25)),
        (Breakfast, Day(25)),
        (Sandwich, Day(26)),
    ];

    [Fact]
    public void Validate_AcceptsKeptOrdersAndDishesServedThatDay()
    {
        Assert.Equal(
            (true, string.Empty),
            FoodOrderRules.Validate(
                [Wanted(Lasagne, 25, 3), Wanted(Deleted, 25, 1), Wanted(VegetableLasagne, 25, 2), Wanted(Sandwich, 26, 1)],
                Current,
                Choices
            )
        );
    }

    public static TheoryData<ParticipantFoodOrderFieldsDto, string> InvalidOrders =>
        new()
        {
            { new ParticipantFoodOrderFieldsDto(null, Day(25), 1), "An order needs a dish and a day" },
            { new ParticipantFoodOrderFieldsDto(Lasagne, null, 1), "An order needs a dish and a day" },
            { new ParticipantFoodOrderFieldsDto(Lasagne, Day(25), null), "The portions must be a whole number of 1 or more" },
            { Wanted(Lasagne, 25, 0), "The portions must be a whole number of 1 or more" },
            { Wanted(Lasagne, 24, 1), "The dish isn't served on that day" },
            // Not served and not kept: an order with 0 portions isn't one the participant has
            { Wanted(Deleted, 26, 1), "The dish isn't served on that day" },
            { Wanted(99, 25, 1), "The dish isn't served on that day" },
        };

    [Theory]
    [MemberData(nameof(InvalidOrders))]
    public void Validate_RefusesAnInvalidOrder(ParticipantFoodOrderFieldsDto order, string error)
    {
        Assert.Equal((false, error), FoodOrderRules.Validate([order], Current, Choices));
    }

    [Fact]
    public void Validate_RefusesTheSameDishTwiceOnADay()
    {
        Assert.Equal(
            (false, "A dish is listed twice on the same day"),
            FoodOrderRules.Validate([Wanted(Lasagne, 25, 3), Wanted(Lasagne, 25, 1)], Current, Choices)
        );
    }

    [Fact]
    public void CheckAllocated_RefusesFewerPortionsThanHandedOutOrOffered_ALeftOutOrderBeing0()
    {
        Assert.Equal(
            (true, string.Empty),
            FoodOrderRules.CheckAllocated([Wanted(Lasagne, 25, 2)], Current)
        );
        Assert.False(FoodOrderRules.CheckAllocated([Wanted(Lasagne, 25, 1)], Current).IsValid);
        Assert.False(FoodOrderRules.CheckAllocated([Wanted(Breakfast, 25, 1)], Current).IsValid);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("participant_edit", HttpStatusCode.Forbidden)]
    [InlineData("food_edit", HttpStatusCode.Forbidden)]
    [InlineData("entrance_participant_edit", HttpStatusCode.Forbidden)]
    [InlineData("food_participant_edit", HttpStatusCode.NotFound)]
    public async Task Food_NeedsFoodParticipantEdit(string? privilege, HttpStatusCode expected)
    {
        // An unknown participant: 404 once the user may change a participant's food at all
        using var client =
            privilege == null
                ? factory.CreateClient()
                : await new TestHelper(factory).CreateClientWithPrivilegeAsync(privilege);

        Assert.Equal(expected, (await client.GetAsync("/api/participants/987654/food", Ct)).StatusCode);
        Assert.Equal(
            expected,
            (
                await client.PutAsJsonAsync("/api/participants/987654/food", new UpdateParticipantFoodDto([]), Ct)
            ).StatusCode
        );
    }
}
