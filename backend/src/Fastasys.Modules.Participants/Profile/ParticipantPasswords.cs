using Fastasys.ApiService.Contracts;
using System.Globalization;
using System.Security.Cryptography;
using Fastasys.ApiService.Modules.Participants.Contracts;

namespace Fastasys.ApiService.Services;

/// <summary>
/// The participant's password (the previous system deltagere.password): the 6 digits that load and edit their signup, and log into
/// the Fastaval app. The previous system made it with mt_rand, stored it as plain text, compared it loosely and showed it to staff
/// (S1). Agreed 2026-12-06: still 6 digits (the app needs that), made with a cryptographic random generator, stored as
/// a BCrypt hash, shown once (after the signup is confirmed, or to the staff member who makes a new one), and locked
/// for 15 minutes after 10 wrong tries in a row.
/// </summary>
public static class ParticipantPasswords
{
    public const int MaxFailedAttempts = 10;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    // The previous system: sprintf('%06d', mt_rand(100000, 999999)), so the first digit is never 0
    private const int Lowest = 100000;
    private const int Highest = 999999;

    public static string Generate() =>
        RandomNumberGenerator.GetInt32(Lowest, Highest + 1).ToString(CultureInfo.InvariantCulture);

    // Gives the participant a new password and returns it; an earlier lock is lifted
    public static string Renew(ParticipantProfileData participant)
    {
        var password = Generate();
        participant.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
        participant.FailedPasswordAttempts = 0;
        participant.PasswordLockedUntil = null;
        return password;
    }

    public enum Check
    {
        Correct,
        Wrong,
        Locked,
    }

    /// <summary>
    /// Finds the participant among the candidates (one by number, or all with an e-mail address) whose password it is,
    /// and counts the try on them (the caller saves): the right one's wrong tries are reset; without one, every candidate
    /// whose password isn't locked gets a wrong try. Locked: every candidate's password is locked, so none was checked.
    /// A participant without a password has no right one.
    /// </summary>
    public static (Check Check, T? Participant) Verify<T>(
        IReadOnlyList<T> candidates,
        string? password,
        DateTime nowUtc
    ) where T : ParticipantProfileData
    {
        var open = candidates.Where(candidate => !IsLocked(candidate, nowUtc)).ToList();
        if (candidates.Count > 0 && open.Count == 0)
        {
            return (Check.Locked, null);
        }

        // Email is not a unique identifier. Never pick the first registration when two
        // registrations sharing that address happen to have the same six-digit code.
        var matches = open.Where(candidate => Matches(candidate, password)).Take(2).ToList();
        if (matches.Count > 1)
            return (Check.Wrong, null);
        var found = matches.SingleOrDefault();
        if (found != null)
        {
            if (candidates.Any(candidate => candidate != found && IsLocked(candidate, nowUtc) && Matches(candidate, password)))
                return (Check.Wrong, null);
            found.FailedPasswordAttempts = 0;
            found.PasswordLockedUntil = null;
            return (Check.Correct, found);
        }

        foreach (var candidate in open)
        {
            candidate.FailedPasswordAttempts++;
            if (candidate.FailedPasswordAttempts >= MaxFailedAttempts)
            {
                candidate.FailedPasswordAttempts = 0;
                candidate.PasswordLockedUntil = nowUtc + LockDuration;
            }
        }
        return (Check.Wrong, null);
    }

    public static bool IsLocked(ParticipantProfileData participant, DateTime nowUtc) =>
        participant.PasswordLockedUntil is { } until && until > nowUtc;

    private static bool Matches(ParticipantProfileData participant, string? password) =>
        participant.PasswordHash != null
        && !string.IsNullOrEmpty(password)
        && BCrypt.Net.BCrypt.Verify(password, participant.PasswordHash);
}
