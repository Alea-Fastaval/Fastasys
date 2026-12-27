using Fastasys.ApiService.Conventions;

namespace Fastasys.ApiService.Modules.Signup.Contracts;

/// <summary>Evaluates the public signup calendar in Europe/Copenhagen.</summary>
public static class SignupOpeningRules
{
    // Ordinary signup ends on its deadline (inclusive). When the convention end is configured, late signup can
    // continue through that day; never open indefinitely if no ending date is known.
    public static bool IsOpen(DateTime? signupStartLocal, DateOnly? lastDay, DateTime nowUtc) =>
        signupStartLocal is DateTime starts
        && lastDay is DateOnly ends
        && nowUtc >= ConventionTime.CopenhagenToUtc(starts)
        && !HasEnded(ends, nowUtc);

    public static bool HasEnded(DateOnly? lastDay, DateTime nowUtc) =>
        lastDay is DateOnly ends && ConventionTime.DateFromStoredUtc(nowUtc) > ends;

    // The previous system left the junior page out before con.juniorsignup. The junior signup is part of the signup, so it also
    // needs the signup to be open. Closed while its start isn't set (the 2027 date isn't known yet).
    public static bool IsJuniorOpen(bool isSignupOpen, DateTime? juniorSignupStart, DateTime nowUtc) =>
        isSignupOpen && juniorSignupStart is DateTime start && nowUtc >= ConventionTime.CopenhagenToUtc(start);

    // Late from 00:00 Danish time the day after the signup end, the same rule as the participant page's red "Tilmeldt"
    public static bool IsLate(DateOnly? signupEnd, DateTime nowUtc) => signupEnd is DateOnly end && ConventionTime.DateFromStoredUtc(nowUtc) > end;
}
