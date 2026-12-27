namespace Fastasys.ApiService.Services;

/// <summary>
/// What a participant pays for each part of the convention: the lines of the previous system Pris breakdown box
/// (Deltagere::calc* in entities/deltagere.php). Amounts are in DKK with øre, since food prices may have øre.
/// </summary>
public static class PriceRules
{
    // A wear order: Amount pieces at the price for the participant's category
    public sealed record WearOrder(int UnitPrice, int Amount);

    // A signup wish or a spot on an activity. Only players pay the activity's price.
    public sealed record ActivityRow(bool IsPlayer, int Price);

    // calcWear: the price of each order times its amount
    public static decimal Wear(IEnumerable<WearOrder> orders) =>
        orders.Sum(o => (decimal)o.UnitPrice * o.Amount);

    // calcActivities: the activity's price for each row as a player; game master and designer rows are free.
    // Every row counts, so two wishes to play runs of a paid activity count its price twice.
    public static decimal Activities(IEnumerable<ActivityRow> rows) =>
        rows.Where(r => r.IsPlayer).Sum(r => (decimal)r.Price);
}
