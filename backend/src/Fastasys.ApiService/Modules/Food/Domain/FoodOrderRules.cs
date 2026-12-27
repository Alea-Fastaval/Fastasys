using Fastasys.ApiService.Modules.Food.Contracts;

namespace Fastasys.ApiService.Modules.Food.Domain;

public static class FoodOrderRules
{
    // An existing order of the participant, as Validate and CheckAllocated see it
    public record CurrentOrder(int Quantity, int Allocated);

    // Returns whether the posted orders are valid and, if not, why. Invalid input is expected, so it never throws.
    // current holds the participant's orders by dish and day (with 0 portions too); choices are the dishes the page
    // offers on each day. An order the participant has (with portions) is kept without being a choice, like the
    // tickets and wear on this page; any other order must be one of the choices.
    public static (bool IsValid, string Error) Validate(
        IReadOnlyList<ParticipantFoodOrderFieldsDto> orders,
        IReadOnlyDictionary<(int FoodTypeId, DateOnly Date), CurrentOrder> current,
        IReadOnlySet<(int FoodTypeId, DateOnly Date)> choices
    )
    {
        var listed = new HashSet<(int, DateOnly)>();
        foreach (var order in orders)
        {
            if (order.FoodTypeId is not { } foodTypeId || order.Date is not { } date)
                return (false, "An order needs a dish and a day");
            // The previous system had one meal per row; main's orders have portions. 0 portions means no order: leave it out.
            if (order.Quantity is null or < 1)
                return (false, "The portions must be a whole number of 1 or more");
            if (!listed.Add((foodTypeId, date)))
                return (false, "A dish is listed twice on the same day");

            var isKept = current.TryGetValue((foodTypeId, date), out var had) && had.Quantity > 0;
            if (!isKept && !choices.Contains((foodTypeId, date)))
                return (false, "The dish isn't served on that day");
        }

        return (true, string.Empty);
    }

    // Returns whether every order keeps at least the portions that are handed out or offered on the marketplace (an
    // order left out gets 0 portions). Main's food page refuses the same (FoodController.SetOrder).
    public static (bool IsValid, string Error) CheckAllocated(
        IReadOnlyList<ParticipantFoodOrderFieldsDto> orders,
        IReadOnlyDictionary<(int FoodTypeId, DateOnly Date), CurrentOrder> current
    )
    {
        foreach (var ((foodTypeId, date), order) in current)
        {
            var quantity = orders.FirstOrDefault(o => o.FoodTypeId == foodTypeId && o.Date == date)?.Quantity ?? 0;
            if (quantity < order.Allocated)
                return (false, "Portions that are handed out or offered on the food marketplace can't be removed");
        }

        return (true, string.Empty);
    }
}
