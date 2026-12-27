namespace Fastasys.ApiService.Modules.Signup.Contracts;

/// <summary>Evaluates the public signup calendar in Europe/Copenhagen.</summary>
public static class SignupOpeningRules
{
    private static readonly TimeZoneInfo Copenhagen = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");

    // Ordinary signup ends on its deadline (inclusive). When the convention end is configured, late signup can
    // continue through that day; never open indefinitely if no ending date is known.
    public static bool IsOpen(DateTime? signupStartLocal, DateOnly? lastDay, DateTime nowUtc) =>
        signupStartLocal is DateTime starts
        && lastDay is DateOnly ends
        && nowUtc >= CopenhagenToUtc(starts)
        && !HasEnded(ends, nowUtc);

    public static bool HasEnded(DateOnly? lastDay, DateTime nowUtc) =>
        lastDay is DateOnly ends && DanishDate(nowUtc) > ends;

    public static bool ExistsInCopenhagen(DateTime wallClock) =>
        !Copenhagen.IsInvalidTime(DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified));

    // The previous system left the junior page out before con.juniorsignup. The junior signup is part of the signup, so it also
    // needs the signup to be open. Closed while its start isn't set (the 2027 date isn't known yet).
    public static bool IsJuniorOpen(bool isSignupOpen, DateTime? juniorSignupStart, DateTime nowUtc) =>
        isSignupOpen && juniorSignupStart is DateTime start && nowUtc >= CopenhagenToUtc(start);

    // Late from 00:00 Danish time the day after the signup end, the same rule as the participant page's red "Tilmeldt"
    public static bool IsLate(DateOnly? signupEnd, DateTime nowUtc) => signupEnd is DateOnly end && DanishDate(nowUtc) > end;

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

    public static DateTime UtcToCopenhagen(DateTime instant) =>
        TimeZoneInfo.ConvertTimeFromUtc(instant, Copenhagen);

    private static DateOnly DanishDate(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Copenhagen));
}
