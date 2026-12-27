using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Settings;

public sealed class SignupStatusReader(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock)
{
    public async Task<SignupStatusDto> ReadAsync(CancellationToken ct) =>
        ToStatusDto(await ConventionOptions.ReadSettingsAsync(db, ct), convention.Value, clock.GetUtcNow().UtcDateTime);

    public static SignupStatusDto ToStatusDto(SignupSettings? settings, ConventionOptions defaults, DateTime nowUtc)
    {
        var convention = ConventionOptions.Resolve(defaults, settings);
        var finalDay = convention.End ?? convention.SignupEnd;
        var isOpen = SignupOpeningRules.IsOpen(convention.SignupStartLocal, finalDay, nowUtc);
        return new SignupStatusDto(
            isOpen,
            isOpen && SignupOpeningRules.IsLate(convention.SignupEnd, nowUtc),
            SignupOpeningRules.IsJuniorOpen(isOpen, convention.JuniorSignupStart, nowUtc),
            convention.SignupStartLocal is { } localStart ? DateOnly.FromDateTime(localStart) : null,
            convention.SignupEnd,
            convention.JuniorSignupStart is DateTime junior ? ConventionTime.CopenhagenToUtc(junior) : null,
            convention.Start,
            convention.End,
            convention.PayByDay,
            convention.SignupStartLocal is DateTime start ? ConventionTime.CopenhagenToUtc(start) : null,
            SignupOpeningRules.HasEnded(finalDay, nowUtc)
        );
    }
}
