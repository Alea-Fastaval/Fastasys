using System.Security.Cryptography;
using System.Text;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Microsoft.EntityFrameworkCore;
using Fastasys.ApiService.Services;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Settings;

internal sealed record SignupReviewSnapshot(SignupStatusDto Status, string Context);

public sealed class SignupStatusReader(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock)
{
    public async Task<SignupStatusDto> ReadAsync(CancellationToken ct)
    {
        var settings = await ConventionOptions.ReadSettingsAsync(db, ct);
        var module = await db.SignupConfigModules.AsNoTracking().SingleOrDefaultAsync(m => m.Key == SignupPublicRelease.Key, ct);
        var release = SignupPublicRelease.Read(module?.Revision ?? 0, module?.Definition);
        return ToStatusDto(settings, convention.Value, clock.GetUtcNow().UtcDateTime, release);
    }

    // Call while holding the shared release transaction fence. Internal binding details never enter a public DTO.
    internal async Task<SignupReviewSnapshot> ReadReviewSnapshotAsync(int? participantId, CancellationToken ct)
    {
        var settings = await ConventionOptions.ReadSettingsAsync(db, ct);
        var module = await db.SignupConfigModules.AsNoTracking().SingleOrDefaultAsync(m => m.Key == SignupPublicRelease.Key, ct);
        var latestSubmission = participantId is int id
            ? await db.SignupSubmissions.AsNoTracking().Where(s => s.ParticipantId == id && s.ConfirmedAt != null)
                .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id)
                .Select(s => (int?)s.Id).FirstOrDefaultAsync(ct)
            : null;
        var year = ConventionOptions.Resolve(convention.Value, settings).Start?.Year;
        var value = FormattableString.Invariant($"v1:{participantId}:{latestSubmission}:{settings?.DatesRevision}:{year}:{module?.Revision}:{module?.Definition}");
        var release = SignupPublicRelease.Read(module?.Revision ?? 0, module?.Definition);
        return new(ToStatusDto(settings, convention.Value, clock.GetUtcNow().UtcDateTime, release),
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))));
    }

    public static SignupStatusDto ToStatusDto(SignupSettings? settings, ConventionOptions defaults, DateTime nowUtc, SignupPublicRelease? release = null)
    {
        var convention = ConventionOptions.Resolve(defaults, settings);
        var finalDay = convention.End ?? convention.SignupEnd;
        var isOpen = SignupOpeningRules.IsOpen(convention.SignupStartLocal, finalDay, nowUtc);
        return new SignupStatusDto(
            isOpen,
            isOpen && SignupOpeningRules.IsLate(convention.SignupEnd, nowUtc),
            SignupOpeningRules.IsJuniorOpen(isOpen && !SignupOpeningRules.IsLate(convention.SignupEnd, nowUtc), convention.JuniorSignupStart, nowUtc),
            convention.SignupStartLocal is { } localStart ? DateOnly.FromDateTime(localStart) : null,
            convention.SignupEnd,
            convention.JuniorSignupStart is DateTime junior ? ConventionTime.CopenhagenToUtc(junior) : null,
            convention.Start,
            convention.End,
            convention.PayByDay,
            convention.SignupStartLocal is DateTime start ? ConventionTime.CopenhagenToUtc(start) : null,
            SignupOpeningRules.HasEnded(finalDay, nowUtc),
            release?.AppliesTo(settings?.DatesRevision ?? 0, convention.Start?.Year) == true
        );
    }
}
