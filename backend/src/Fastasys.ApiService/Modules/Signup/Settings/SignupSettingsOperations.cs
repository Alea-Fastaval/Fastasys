using Fastasys.ApiService.Conventions;
using Fastasys.Modules.Signup;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Settings;

public sealed record UpdateSignupPublicReleaseDto(bool Enabled, int ReleaseRevision, int DatesRevision);

public enum SignupDateOutcome { Saved, Invalid, Stale }
public sealed record SignupDateResult(SignupDateOutcome Outcome, SignupSettingsDto? Settings = null, string? Code = null);

public sealed class SignupSettingsOperations(SignupFormData db, IOptions<ConventionOptions> convention, TimeProvider clock, IJuniorSignupSettingsGuard? juniorGroups = null)
{
    public async Task<SignupSettingsDto> ReadAsync(CancellationToken ct) =>
        ToDto(await db.ReadSettingsAsync(ct), await db.ReadPublicReleaseAsync(ct));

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

        await using var lease = juniorGroups is null ? null : await juniorGroups.AcquireWriteLeaseAsync(ct);
        if (juniorGroups is not null && !await juniorGroups.PreservesConfiguredGroupDaysAsync(values.ConventionStart, values.ConventionEnd, ct))
            return new(SignupDateOutcome.Stale, Code: "junior_group_day_settings_in_use");
        var settings = await db.SaveDatesAsync(values, ct);
        if (settings is null) return new(SignupDateOutcome.Stale, Code: "stale_dates");

        return new(SignupDateOutcome.Saved, ToDto(settings, await db.ReadPublicReleaseAsync(ct)));
    }

    public async Task<SignupDateResult> SavePublicReleaseAsync(UpdateSignupPublicReleaseDto values, CancellationToken ct)
    {
        var settings = await db.ReadSettingsAsync(ct);
        var dates = ConventionOptions.Resolve(convention.Value, settings);
        if ((settings?.DatesRevision ?? 0) != values.DatesRevision)
            return new(SignupDateOutcome.Stale, Code: "stale_dates");

        // Require an explicit saved schedule for the current edition. Release never opens signup outside the dates.
        if (values.Enabled && (settings is not { DatesRevision: > 0 } || dates.Start is null
            || dates.SignupStartLocal is null || dates.SignupEnd is null))
            return new(SignupDateOutcome.Invalid, Code: "release_schedule_required");

        if (!await db.SavePublicReleaseAsync(new(values.ReleaseRevision, values.Enabled, values.DatesRevision, dates.Start?.Year), ct))
            return new(SignupDateOutcome.Stale, Code: "stale_release");

        return new(SignupDateOutcome.Saved, await ReadAsync(ct));
    }

    private SignupSettingsDto ToDto(SignupSettings? settings, SignupPublicRelease release)
    {
        var dates = ConventionOptions.Resolve(convention.Value, settings);
        return new SignupSettingsDto(
            SignupStatusReader.ToStatusDto(settings, convention.Value, clock.GetUtcNow().UtcDateTime, release),
            settings?.DatesRevision ?? 0,
            dates.SignupStartLocal,
            dates.JuniorSignupStart is { } junior ? DateTime.SpecifyKind(junior, DateTimeKind.Unspecified) : null,
            release.Revision
        );
    }


}
