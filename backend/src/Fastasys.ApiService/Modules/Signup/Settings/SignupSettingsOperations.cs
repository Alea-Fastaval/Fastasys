using Fastasys.ApiService.Conventions;
using Fastasys.Modules.Signup;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Settings;

public enum SignupDateOutcome { Saved, Invalid, Stale }
public sealed record SignupDateResult(SignupDateOutcome Outcome, SignupSettingsDto? Settings = null, string? Code = null);

public sealed class SignupSettingsOperations(SignupFormData db, IOptions<ConventionOptions> convention, TimeProvider clock)
{
    public async Task<SignupSettingsDto> ReadAsync(CancellationToken ct) =>
        ToDto(await db.ReadSettingsAsync(ct));

    public async Task<SignupDateResult> SaveAsync(UpdateSignupDatesDto values, CancellationToken ct)
    {
        var openingDay = values.SignupStartLocal is { } opening ? DateOnly.FromDateTime(opening) : (DateOnly?)null;
        if (
            openingDay > values.SignupEnd
            || openingDay > values.ConventionEnd
            || values.SignupEnd > values.ConventionEnd
            || values.ConventionStart > values.ConventionEnd
        )
            return new(SignupDateOutcome.Invalid, Code: "date_order");
        if (
            values.SignupStartLocal is { Kind: not DateTimeKind.Unspecified }
            || values.JuniorSignupStartLocal is { Kind: not DateTimeKind.Unspecified }
        )
            return new(SignupDateOutcome.Invalid, Code: "local_time_required");
        if (values.SignupStartLocal is { } localStart && !ConventionTime.ExistsInCopenhagen(localStart))
            return new(SignupDateOutcome.Invalid, Code: "nonexistent_local_time");

        var settings = await db.SaveDatesAsync(values, ct);
        if (settings is null) return new(SignupDateOutcome.Stale, Code: "stale_dates");

        return new(SignupDateOutcome.Saved, ToDto(settings));
    }

    private SignupSettingsDto ToDto(SignupSettings? settings)
    {
        var dates = ConventionOptions.Resolve(convention.Value, settings);
        return new SignupSettingsDto(
            SignupStatusReader.ToStatusDto(settings, convention.Value, clock.GetUtcNow().UtcDateTime),
            settings?.DatesRevision ?? 0,
            dates.SignupStartLocal,
            dates.JuniorSignupStart is { } junior ? DateTime.SpecifyKind(junior, DateTimeKind.Unspecified) : null
        );
    }


}
