namespace Fastasys.ApiService.Modules.HeroForce.Domain;

public static class HeroShiftTiming
{
    public const int ArrivalLeadMinutes = 15;

    public static bool IsValid(DateTime start, DateTime end) => start >= DateTime.MinValue.AddMinutes(ArrivalLeadMinutes) && end > start && end - start <= TimeSpan.FromHours(3);
    public static DateTime Arrival(DateTime start) => start.AddMinutes(-ArrivalLeadMinutes);
}
