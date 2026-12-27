namespace Fastasys.ApiService.Modules.Wear.Contracts;

public sealed record WearOrderPrice(int UnitPrice, int Amount);

public static class WearPriceRules
{
    public static decimal Total(IEnumerable<WearOrderPrice> orders) => orders.Sum(o => (decimal)o.UnitPrice * o.Amount);
}
