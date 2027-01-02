namespace Fastasys.ApiService.Conventions;

public static class ConventionTime
{
    private static readonly TimeZoneInfo Copenhagen = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");

    public static DateOnly DateAt(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Copenhagen).DateTime);

    public static DateTime LocalFromUtc(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, Copenhagen);

    public static DateOnly DateFromUtc(DateTime utc) =>
        DateOnly.FromDateTime(LocalFromUtc(utc));

    // Historical timestamp columns store UTC even when the provider supplies an unspecified DateTime.Kind.
    public static DateOnly DateFromStoredUtc(DateTime utc) =>
        DateFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    // Programme and signup share the same convention day, including starts before the configured cutoff.
    public static DateOnly ConventionDayFromStoredUtc(DateTime utc, int cutoff)
    {
        var local = LocalFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        var day = DateOnly.FromDateTime(local);
        return local.Hour < cutoff ? day.AddDays(-1) : day;
    }

    public static bool ExistsInCopenhagen(DateTime wallClock) =>
        !Copenhagen.IsInvalidTime(DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified));

    // A Danish wall-clock time as a UTC instant. A time that doesn't exist because the clocks are put forward
    // (02:00-03:00 on the last Sunday of March) is moved an hour later, as agreed on 2026-11-11 for the datetime
    // forms (the previous system's strtotime does the same). A time that exists twice in October is read as winter time.
    public static DateTime CopenhagenToUtc(DateTime wallClock)
    {
        var local = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        if (Copenhagen.IsInvalidTime(local))
            local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, Copenhagen);
    }
}
