namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

public static class HeroPeriodHours
{
    // The hours the previous system stores after the date in period, e.g. "2027-03-24 7-12"
    public static string Text(HeroPeriod period) =>
        period switch
        {
            HeroPeriod.Morning => "7-12",
            HeroPeriod.Afternoon => "12-17",
            HeroPeriod.Evening => "17-24",
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, "Unknown hero period"),
        };
}
