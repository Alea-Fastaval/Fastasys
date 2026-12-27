namespace Fastasys.ApiService.Modules.Food.Contracts;

public static class FoodDates
{
    public static DateTime OrderDate(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
}
