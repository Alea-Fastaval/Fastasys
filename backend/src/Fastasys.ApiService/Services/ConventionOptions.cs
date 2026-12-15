using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Services;

/// <summary>
/// The convention's dates (the previous system config.ini con.*), from the "Convention" section of the configuration: appsettings.json,
/// or for example <c>Convention__Start</c>. These are defaults until the first date edit in Signup Settings.
/// </summary>
public class ConventionOptions
{
    public const string Section = "Convention";

    public static Task<SignupSettings?> ReadSettingsAsync(FastasysDbContext db, CancellationToken ct = default) =>
        db.SignupSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == SignupSettings.SingletonId, ct);

    public static async Task<ConventionOptions> ReadEffectiveAsync(
        FastasysDbContext db,
        ConventionOptions defaults,
        CancellationToken ct = default
    ) => Resolve(defaults, await ReadSettingsAsync(db, ct));

    public static ConventionOptions Resolve(ConventionOptions defaults, SignupSettings? settings)
    {
        var edited = settings is { DatesRevision: > 0 };
        var legacyStart = edited ? settings!.SignupStart : defaults.SignupStart;
        return new ConventionOptions
        {
            Start = edited ? settings!.ConventionStart : defaults.Start,
            End = edited ? settings!.ConventionEnd : defaults.End,
            SignupStart = legacyStart,
            // A previously closed schedule did not authorize opening. Keep it closed until an editor saves an opening.
            SignupStartLocal = settings?.SignupStartLocal
                ?? (settings is { IsOpen: true } ? legacyStart?.ToDateTime(TimeOnly.MinValue) : null),
            SignupEnd = edited ? settings!.SignupEnd : defaults.SignupEnd,
            JuniorSignupStart = edited ? settings!.JuniorSignupStart : defaults.JuniorSignupStart,
            PayByDay = edited ? settings!.PayByDay : defaults.PayByDay,
        };
    }

    // The previous system con.start: the convention's first day. Ages are measured on this day, as in the previous system.
    public DateOnly? Start { get; set; }

    // The previous system con.end: the convention's last day
    public DateOnly? End { get; set; }

    // Legacy deployment date, applied at midnight only if the previous schedule was armed.
    public DateOnly? SignupStart { get; set; }

    // Effective opening time, represented as an unspecified Copenhagen wall-clock value.
    public DateTime? SignupStartLocal { get; private set; }

    // The previous system con.signupend: the last day of the ordinary signup. A signup later than this day (Danish time) is a late
    // signup. The previous system already counted the day itself as late; agreed on 2026-11-18 that it is still on time.
    public DateOnly? SignupEnd { get; set; }

    // The previous system con.juniorsignup: when Fastaval Junior's signup opens, as Danish wall-clock time, e.g.
    // "2027-01-15T10:00". It opens separately from the main signup (the user, 2026-11-24).
    public DateTime? JuniorSignupStart { get; set; }

    // The previous system con.paybyday: the last day of payment
    public DateOnly? PayByDay { get; set; }
}
