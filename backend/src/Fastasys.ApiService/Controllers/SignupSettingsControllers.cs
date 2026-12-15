using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

// Calendar dates are Danish dates. SignupOpensAt and JuniorSignupStart are UTC instants.
public record SignupStatusDto(
    bool IsSignupOpen,
    bool IsLateSignup,
    bool IsJuniorSignupOpen,
    DateOnly? SignupStart,
    DateOnly? SignupEnd,
    DateTime? JuniorSignupStart,
    DateOnly? ConventionStart,
    DateOnly? ConventionEnd,
    DateOnly? PayByDay,
    DateTime? SignupOpensAt = null,
    bool IsSignupFinished = false
);

public record SignupSettingsDto(
    SignupStatusDto Status,
    int DatesRevision,
    DateTime? SignupStartLocal,
    DateTime? JuniorSignupStartLocal
);

public record UpdateSignupDatesDto
{
    public required int Revision { get; init; }
    public required DateTime? SignupStartLocal { get; init; }
    public required DateOnly? SignupEnd { get; init; }
    public required DateTime? JuniorSignupStartLocal { get; init; }
    public required DateOnly? ConventionStart { get; init; }
    public required DateOnly? ConventionEnd { get; init; }
    public required DateOnly? PayByDay { get; init; }
}

/// <summary>The Copenhagen signup calendar managed by signup editors.</summary>
[ApiController]
[Route("api/management/signup-settings")]
[Authorize(Policy = "SignupManagement")]
public class SignupSettingsController(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    TimeProvider clock,
    ILogger<SignupSettingsController> logger
) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SignupSettingsDto>> Get(CancellationToken ct)
    {
        return Ok(ToDto(await ConventionOptions.ReadSettingsAsync(db, ct)));
    }

    [HttpPut("dates")]
    public async Task<ActionResult<SignupSettingsDto>> UpdateDates(UpdateSignupDatesDto values, CancellationToken ct)
    {
        var openingDay = values.SignupStartLocal is { } opening ? DateOnly.FromDateTime(opening) : (DateOnly?)null;
        if (
            openingDay > values.SignupEnd
            || openingDay > values.ConventionEnd
            || values.SignupEnd > values.ConventionEnd
            || values.ConventionStart > values.ConventionEnd
        )
            return BadRequest(new { code = "date_order" });
        if (
            values.SignupStartLocal is { Kind: not DateTimeKind.Unspecified }
            || values.JuniorSignupStartLocal is { Kind: not DateTimeKind.Unspecified }
        )
            return BadRequest(new { code = "local_time_required" });
        if (values.SignupStartLocal is { } localStart && !SignupOpeningRules.ExistsInCopenhagen(localStart))
            return BadRequest(new { code = "nonexistent_local_time" });

        var settings = await db.SignupSettings.SingleOrDefaultAsync(s => s.Id == SignupSettings.SingletonId, ct);
        if ((settings?.DatesRevision ?? 0) != values.Revision)
            return Conflict(new { code = "stale_dates" });

        if (settings == null)
        {
            settings = new SignupSettings();
            db.SignupSettings.Add(settings);
        }

        settings.SignupStartLocal = values.SignupStartLocal;
        settings.SignupStart = openingDay;
        // An intentional schedule edit supersedes the legacy switch, including clearing the opening time.
        settings.IsOpen = false;
        settings.SignupEnd = values.SignupEnd;
        settings.JuniorSignupStart = values.JuniorSignupStartLocal;
        settings.ConventionStart = values.ConventionStart;
        settings.ConventionEnd = values.ConventionEnd;
        settings.PayByDay = values.PayByDay;
        settings.DatesRevision++;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { code = "stale_dates" });
        }

        logger.LogInformation("Signup dates updated by user {UserId}", User.FindFirstValue(ClaimTypes.NameIdentifier));
        return Ok(ToDto(settings));
    }

    private SignupSettingsDto ToDto(SignupSettings? settings)
    {
        var dates = ConventionOptions.Resolve(convention.Value, settings);
        return new SignupSettingsDto(
            ToStatusDto(settings, convention.Value, clock.GetUtcNow().UtcDateTime),
            settings?.DatesRevision ?? 0,
            dates.SignupStartLocal,
            dates.JuniorSignupStart is { } junior ? DateTime.SpecifyKind(junior, DateTimeKind.Unspecified) : null
        );
    }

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
            convention.JuniorSignupStart is DateTime junior ? SignupOpeningRules.CopenhagenToUtc(junior) : null,
            convention.Start,
            convention.End,
            convention.PayByDay,
            convention.SignupStartLocal is DateTime start ? SignupOpeningRules.CopenhagenToUtc(start) : null,
            SignupOpeningRules.HasEnded(finalDay, nowUtc)
        );
    }
}

/// <summary>
/// The signup's state for the public signup, so anyone may read it, with the signup client's CORS and request limit.
/// </summary>
[ApiController]
[Route("api/signup/status")]
[AllowAnonymous]
[EnableCors(SignupClientOptions.CorsPolicy)]
[EnableRateLimiting(SignupClientOptions.ReadRateLimit)]
public class SignupStatusController(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock)
    : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SignupStatusDto>> Get(CancellationToken ct)
    {
        var settings = await ConventionOptions.ReadSettingsAsync(db, ct);
        return Ok(SignupSettingsController.ToStatusDto(
            settings,
            convention.Value,
            clock.GetUtcNow().UtcDateTime
        ));
    }
}
