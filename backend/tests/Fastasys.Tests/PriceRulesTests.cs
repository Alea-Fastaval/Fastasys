using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using static Fastasys.ApiService.Modules.Food.Contracts.MealPriceRules;
using static Fastasys.ApiService.Modules.Tickets.Contracts.TicketPriceRules;
using static Fastasys.ApiService.Modules.Activities.Contracts.PriceRules;

namespace Fastasys.Tests;

// Pins the previous system Deltagere::calcEntry, calcFood, calcWear, calcActivities, calcAlea and calcOtherStuff
// (entities/deltagere.php), with main's food orders in place of the previous system's meals (agreed 2026-12-05)
public class PriceRulesTests
{
    // Wednesday 24 March 2027 plus the given days
    private static DateTime Day(int days) => new DateTime(2027, 3, 24, 0, 0, 0, DateTimeKind.Utc).AddDays(days);

    private static FoodOrder Breakfast(int day, decimal price = 40m, int quantity = 1, int foodTypeId = 1) =>
        new(Day(day), foodTypeId, price, MealPeriod.Breakfast, quantity);

    private static FoodOrder Dinner(int day, decimal price = 60m, int quantity = 1, int foodTypeId = 2) =>
        new(Day(day), foodTypeId, price, MealPeriod.Dinner, quantity);

    private static readonly TicketPriceFact[] Tickets =
    [
        new(TicketKind.Entrance, 400),
        new(TicketKind.Entrance, 120),
        new(TicketKind.Sleeping, 150),
        new(TicketKind.AleaMembership, 50),
        new(TicketKind.Other, 75),
        new(TicketKind.Other, 300),
    ];

    [Fact]
    public void Entry_AddsTheEntranceAndSleepingTickets()
    {
        // calcEntranceTickets + calcSleepTickets
        Assert.Equal(400 + 120 + 150, Entry(Tickets));
    }

    [Fact]
    public void Alea_AddsTheAleaMemberships()
    {
        Assert.Equal(50, Alea(Tickets));
    }

    [Fact]
    public void Other_AddsTheTicketsThatAreNeitherEntranceSleepingNorAlea()
    {
        // calcOtherStuff: party, fees, "Rig onkel" and the like
        Assert.Equal(75 + 300, Other(Tickets));
    }

    [Fact]
    public void Tickets_AreCountedOnExactlyOneLine()
    {
        Assert.Equal(Tickets.Sum(t => t.Price), Entry(Tickets) + Alea(Tickets) + Other(Tickets));
    }

    // The signup's kinds (agreed 2026-12-06) on the line their the previous system names put them: "Indgang - Junior", "Indgang -
    // Junior Reserve" and "Indgang - Forælder" contain "Indgang", so calcEntranceTickets counted them; the mattress,
    // the fees, the bus, the party and the uncles were calcOtherStuff
    public static TheoryData<TicketKind, bool> SignupKinds =>
        new()
        {
            { TicketKind.Junior, true },
            { TicketKind.JuniorReserve, true },
            { TicketKind.Parent, true },
            { TicketKind.Mattress, false },
            { TicketKind.TicketFee, false },
            { TicketKind.Bus, false },
            { TicketKind.Party, false },
            { TicketKind.RichUncle, false },
            { TicketKind.SecretUncle, false },
            { TicketKind.BankFee, false },
        };

    [Theory]
    [MemberData(nameof(SignupKinds))]
    public void TheSignupKinds_AreEntranceOrOther(TicketKind kind, bool isEntrance)
    {
        TicketPriceFact[] tickets = [new(kind, 100)];

        Assert.Equal(isEntrance ? 100 : 0, Entry(tickets));
        Assert.Equal(0, Alea(tickets));
        Assert.Equal(isEntrance ? 0 : 100, Other(tickets));
        Assert.Equal(isEntrance, TicketKinds.IsEntrance(kind));
    }

    [Fact]
    public void EveryKind_IsCountedOnExactlyOneLine()
    {
        // A kind added later must not fall between the lines
        TicketPriceFact[] tickets = [.. Enum.GetValues<TicketKind>().Select(kind => new TicketPriceFact(kind, 10))];

        Assert.Equal(tickets.Sum(t => t.Price), Entry(tickets) + Alea(tickets) + Other(tickets));
    }

    [Fact]
    public void Food_AddsThePriceOfEveryPortion()
    {
        var orders = new[] { Breakfast(0, quantity: 2), Dinner(0), new FoodOrder(Day(1), 3, 30m, MealPeriod.Lunch, 1) };

        Assert.Equal(2 * 40 + 60 + 30, Food(orders, financialSupport: false));
    }

    [Fact]
    public void Food_KeepsØre()
    {
        // The previous system had whole kroner; main's food prices may have øre
        Assert.Equal(136.50m, Food([Breakfast(0, price: 45.50m, quantity: 3)], financialSupport: false));
    }

    [Fact]
    public void Food_FollowsTheOrdersPortions_AsTheMadbørsMovesThem()
    {
        // Agreed 2026-12-05: a portion sold on the Madbørs leaves the seller's order and joins the buyer's
        var seller = new[] { Dinner(0, quantity: 0) };
        var buyer = new[] { Dinner(0, quantity: 2) };

        Assert.Equal(0, Food(seller, financialSupport: false));
        Assert.Equal(120, Food(buyer, financialSupport: false));
    }

    [Fact]
    public void Food_WithFinancialSupport_TheFirstTwoBreakfastsAndDinnersAreFree()
    {
        // Økonomisk støtte: the first 2 breakfasts and the first 2 dinners by date are free. The input order does not
        // matter: the previous system reads the meals by madtider.dato.
        var orders = new[]
        {
            Breakfast(3, price: 41m), Dinner(3, price: 61m),
            Breakfast(0), Dinner(0), Breakfast(1), Dinner(1),
            Breakfast(2, price: 42m), Dinner(2, price: 62m),
        };

        Assert.Equal(41 + 61 + 42 + 62, Food(orders, financialSupport: true));
    }

    [Fact]
    public void Food_WithFinancialSupport_EachPortionUsesAFreeMeal()
    {
        // An the previous system meal was one portion; a Fastasys order of 3 portions counts as 3 meals
        Assert.Equal(40, Food([Breakfast(0, quantity: 3)], financialSupport: true));
    }

    [Fact]
    public void Food_WithoutFinancialSupport_NothingIsFree()
    {
        Assert.Equal(2 * 40 + 2 * 60, Food([Breakfast(0), Breakfast(1), Dinner(0), Dinner(1)], financialSupport: false));
    }

    [Fact]
    public void Food_LunchAndFoodWithoutAMealPeriodAreNeverFree()
    {
        // The previous system: a meal from 10 to 16 was neither a breakfast nor a dinner. Main's food type has a MealPeriod; one
        // without it is neither (agreed 2026-12-05).
        var orders = new[]
        {
            new FoodOrder(Day(0), 3, 30m, MealPeriod.Lunch, 1),
            new FoodOrder(Day(0), 4, 25m, null, 1),
        };

        Assert.Equal(30 + 25, Food(orders, financialSupport: true));
    }

    [Fact]
    public void Food_MealsWithoutAPriceAreSkipped_AndUseNoFreeMeal()
    {
        // calcFood: "if ($foodprice <= 0) continue;" comes before the free meals, so a free or negative breakfast
        // neither costs nor takes one of the 2 free breakfasts
        var orders = new[]
        {
            Breakfast(0, price: 0m, foodTypeId: 5),
            Breakfast(1, price: -10m, foodTypeId: 6),
            Breakfast(2), Breakfast(3), Breakfast(4, price: 43m),
        };

        Assert.Equal(43, Food(orders, financialSupport: true));
        Assert.Equal(40 + 40 + 43, Food(orders, financialSupport: false));
    }

    [Fact]
    public void Food_OnTheSameDay_TheLowerFoodTypeIdTakesTheFreeMealFirst()
    {
        // The previous system left the order of meals at the same time open; Fastasys orders them by food type id
        var orders = new[] { Dinner(0), Dinner(1, price: 50m, foodTypeId: 9), Dinner(1, price: 70m, foodTypeId: 2) };

        Assert.Equal(50, Food(orders, financialSupport: true));
    }

    [Fact]
    public void FoodPrices_GiveEachOrderItsPrice_InTheOrderGiven_WithTheFreeMealsByDate()
    {
        // The signup's breakdown shows a price per order. The free meals go by date as in Food, whatever order the
        // orders come in (the previous system's applySignup gave them to the meals in the order they were sent; fixed as B3).
        var orders = new[] { Breakfast(2, price: 42m), Dinner(0), Breakfast(0), Breakfast(1, quantity: 2) };

        var (prices, breakfastsLeft, dinnersLeft) = FoodPrices(orders, financialSupport: true);

        Assert.Equal([42m, 0m, 0m, 40m], prices);
        Assert.Equal(0, breakfastsLeft);
        Assert.Equal(1, dinnersLeft);
        Assert.Equal(Food(orders, financialSupport: true), prices.Sum());
    }

    [Fact]
    public void FoodPrices_WithoutFinancialSupport_LeaveNoFreeMeals()
    {
        var (prices, breakfastsLeft, dinnersLeft) = FoodPrices([Breakfast(0), Dinner(0, price: 0m)], false);

        Assert.Equal([40m, 0m], prices);
        Assert.Equal((0, 0), (breakfastsLeft, dinnersLeft));
    }

    [Fact]
    public void Wear_MultipliesEachPriceByItsAmount()
    {
        Assert.Equal(2 * 100 + 250, WearPriceRules.Total([new WearOrderPrice(100, 2), new WearOrderPrice(250, 1)]));
    }

    [Fact]
    public void Activities_CountEveryPlayerRow_ButNoGameMasterOrDesignerRow()
    {
        // calcActivities: aktiviteter.pris for every row with type or tilmeldingstype 'spiller'. Two wishes to play
        // runs of the same activity count its price twice.
        var rows = new[]
        {
            new ActivityRow(IsPlayer: true, Price: 30),
            new ActivityRow(IsPlayer: true, Price: 30),
            new ActivityRow(IsPlayer: false, Price: 30),
            new ActivityRow(IsPlayer: true, Price: 0),
        };

        Assert.Equal(60, Activities(rows));
    }

    [Fact]
    public void Everything_IsFreeWithNothing()
    {
        Assert.Equal(0, Entry([]));
        Assert.Equal(0, Food([], financialSupport: true));
        Assert.Equal(0, WearPriceRules.Total([]));
        Assert.Equal(0, Activities([]));
    }
}
