using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Services;

/// <summary>
/// What a participant pays for each part of the convention: the lines of the previous system Pris breakdown box
/// (Deltagere::calc* in entities/deltagere.php). Amounts are in DKK with øre, since food prices may have øre.
/// </summary>
public static class PriceRules
{
    // With Økonomisk støtte the first 2 breakfasts and the first 2 dinners are free (Deltagere::calcFood)
    public const int FreeBreakfasts = 2;
    public const int FreeDinners = 2;

    // A ticket the participant has (deltagere_indgang)
    public sealed record TicketRow(TicketKind Kind, int Price);

    // A food order: Quantity portions of a food type on a day
    public sealed record FoodOrder(DateTime Date, int FoodTypeId, decimal Price, MealPeriod? MealPeriod, int Quantity);

    // A wear order: Amount pieces at the price for the participant's category
    public sealed record WearOrder(int UnitPrice, int Amount);

    // A signup wish or a spot on an activity. Only players pay the activity's price.
    public sealed record ActivityRow(bool IsPlayer, int Price);

    // calcEntry: the entrance tickets (calcEntranceTickets) plus the sleep tickets (calcSleepTickets).
    // The previous system counted a ticket type that was both twice; a Fastasys ticket type is one kind only.
    public static decimal Entry(IEnumerable<TicketRow> tickets) =>
        tickets.Where(t => TicketKinds.IsEntrance(t.Kind) || t.Kind == TicketKind.Sleeping).Sum(t => (decimal)t.Price);

    // calcAlea: the Alea membership tickets
    public static decimal Alea(IEnumerable<TicketRow> tickets) =>
        tickets.Where(t => t.Kind == TicketKind.AleaMembership).Sum(t => (decimal)t.Price);

    // calcOtherStuff: the tickets that are neither entrance, sleep nor Alea membership (party, fees, "Rig onkel", ...)
    public static decimal Other(IEnumerable<TicketRow> tickets) =>
        tickets
            .Where(t => !TicketKinds.IsEntrance(t.Kind) && t.Kind is not (TicketKind.Sleeping or TicketKind.AleaMembership))
            .Sum(t => (decimal)t.Price);

    // calcFood: every portion costs its food type's price, in date order. A portion with a price of 0 or less is
    // skipped and uses no free meal. With Økonomisk støtte the first FreeBreakfasts breakfast portions and the first
    // FreeDinners dinner portions are free.
    // - the previous system's meals had a time, and a meal before 10 was a breakfast (Madtider::isBreakfast), one at 16 or later a
    //   dinner (isDinner). Main's orders have only a day, so the food type's MealPeriod says it; a food type without
    //   one is neither (agreed 2026-12-05).
    // - An the previous system meal was one portion. A Fastasys order has Quantity portions, each counted like an the previous system meal; the
    //   Madbørs moves portions between orders, so the buyer pays for a bought portion and the seller no longer does
    //   (agreed 2026-12-05).
    // - the previous system left the order of meals at the same time open; here it is by food type id.
    public static decimal Food(IEnumerable<FoodOrder> orders, bool financialSupport) =>
        FoodPrices(orders.ToList(), financialSupport).Prices.Sum();

    // What each order costs under the rules of Food, in the order given, and the free meals left over. The signup shows
    // a price per order (the previous system's applySignup gave the free meals to the meals in the order they were sent; here they
    // go by date like Food, so the breakdown and the participant page agree).
    public static (IReadOnlyList<decimal> Prices, int FreeBreakfastsLeft, int FreeDinnersLeft) FoodPrices(
        IReadOnlyList<FoodOrder> orders,
        bool financialSupport
    )
    {
        var freeBreakfasts = financialSupport ? FreeBreakfasts : 0;
        var freeDinners = financialSupport ? FreeDinners : 0;
        var prices = new decimal[orders.Count];

        var byDate = Enumerable
            .Range(0, orders.Count)
            .OrderBy(i => orders[i].Date)
            .ThenBy(i => orders[i].FoodTypeId);
        foreach (var index in byDate)
        {
            var order = orders[index];
            if (order.Price <= 0)
            {
                continue;
            }

            for (var portion = 0; portion < order.Quantity; portion++)
            {
                if (order.MealPeriod == MealPeriod.Breakfast && freeBreakfasts > 0)
                {
                    freeBreakfasts--;
                }
                else if (order.MealPeriod == MealPeriod.Dinner && freeDinners > 0)
                {
                    freeDinners--;
                }
                else
                {
                    prices[index] += order.Price;
                }
            }
        }

        return (prices, freeBreakfasts, freeDinners);
    }

    // calcWear: the price of each order times its amount
    public static decimal Wear(IEnumerable<WearOrder> orders) =>
        orders.Sum(o => (decimal)o.UnitPrice * o.Amount);

    // calcActivities: the activity's price for each row as a player; game master and designer rows are free.
    // Every row counts, so two wishes to play runs of a paid activity count its price twice.
    public static decimal Activities(IEnumerable<ActivityRow> rows) =>
        rows.Where(r => r.IsPlayer).Sum(r => (decimal)r.Price);
}
