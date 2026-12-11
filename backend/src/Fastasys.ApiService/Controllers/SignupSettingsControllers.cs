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

// Whether the signup is open, with the dates behind it. Dates are Danish calendar days; JuniorSignupStart is a UTC
// instant. Infosys sent the same dates as live values in api/signup/config/main (signup_end, paybyday, con_start,
// junior_signup_open); the open/closed state is new, because it used to be a setting in the WordPress plugin.
public record SignupStatusDto(
    bool IsSignupOpen,
    bool IsLateSignup,
    bool IsJuniorSignupOpen,
    DateOnly? SignupStart,
    DateOnly? SignupEnd,
    DateTime? JuniorSignupStart,
    DateOnly? ConventionStart,
    DateOnly? ConventionEnd,
    DateOnly? PayByDay
);

// IsOpen is the manual switch; Status is the result of the switch and the dates
public record SignupSettingsDto(
    bool IsOpen,
    SignupStatusDto Status,
    int DatesRevision = 0,
    DateTime? JuniorSignupStartLocal = null
);

public record UpdateSignupDatesDto
{
    public required int Revision { get; init; }
    public required DateOnly? SignupStart { get; init; }
    public required DateOnly? SignupEnd { get; init; }
    public required DateTime? JuniorSignupStartLocal { get; init; }
    public required DateOnly? ConventionStart { get; init; }
    public required DateOnly? ConventionEnd { get; init; }
    public required DateOnly? PayByDay { get; init; }
}

public record UpdateSignupSettingsDto
{
    public required bool IsOpen { get; init; }
}

/// <summary>
/// The signup's manual switch (agreed on 2026-11-24: a person makes the final decision to open the signup).
/// </summary>
[ApiController]
[Route("api/management/signup-settings")]
[Authorize(Policy = "SignupManagement")]
public class SignupSettingsController(
    InfosysDbContext db,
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

    [HttpPut]
    public async Task<ActionResult<SignupSettingsDto>> Update(UpdateSignupSettingsDto values, CancellationToken ct)
    {
        var settings = await db.SignupSettings.SingleOrDefaultAsync(
            settings => settings.Id == SignupSettings.SingletonId,
            ct
        );
        if (settings == null)
        {
            settings = new SignupSettings();
            db.SignupSettings.Add(settings);
        }
        settings.IsOpen = values.IsOpen;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { code = "stale_dates" });
        }

        logger.LogInformation(
            "Signup switch set to {IsOpen} by user {UserId}",
            settings.IsOpen,
            User.FindFirstValue(ClaimTypes.NameIdentifier)
        );
        return Ok(ToDto(settings));
    }

    [HttpPut("dates")]
    public async Task<ActionResult<SignupSettingsDto>> UpdateDates(UpdateSignupDatesDto values, CancellationToken ct)
    {
        if (values.SignupStart > values.SignupEnd || values.ConventionStart > values.ConventionEnd)
            return BadRequest(new { code = "date_order" });
        if (values.JuniorSignupStartLocal is { Kind: not DateTimeKind.Unspecified })
            return BadRequest(new { code = "local_time_required" });

        var settings = await db.SignupSettings.SingleOrDefaultAsync(s => s.Id == SignupSettings.SingletonId, ct);
        if ((settings?.DatesRevision ?? 0) != values.Revision)
            return Conflict(new { code = "stale_dates" });

        var before = ToDto(settings).Status;
        if (settings == null)
        {
            settings = new SignupSettings();
            db.SignupSettings.Add(settings);
        }

        settings.SignupStart = values.SignupStart;
        settings.SignupEnd = values.SignupEnd;
        settings.JuniorSignupStart = values.JuniorSignupStartLocal;
        settings.ConventionStart = values.ConventionStart;
        settings.ConventionEnd = values.ConventionEnd;
        settings.PayByDay = values.PayByDay;
        settings.DatesRevision++;
        var after = ToDto(settings).Status;
        if ((!before.IsSignupOpen && after.IsSignupOpen) || (!before.IsJuniorSignupOpen && after.IsJuniorSignupOpen))
            return Conflict(new { code = "would_open" });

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
        var isOpen = settings?.IsOpen ?? false;
        return new SignupSettingsDto(
            isOpen,
            ToStatusDto(isOpen, dates, clock.GetUtcNow().UtcDateTime),
            settings?.DatesRevision ?? 0,
            dates.JuniorSignupStart is { } junior ? DateTime.SpecifyKind(junior, DateTimeKind.Unspecified) : null
        );
    }

    public static SignupStatusDto ToStatusDto(bool isSwitchedOn, ConventionOptions convention, DateTime nowUtc)
    {
        var isOpen = SignupOpeningRules.IsOpen(isSwitchedOn, convention.SignupStart, nowUtc);
        return new SignupStatusDto(
            isOpen,
            SignupOpeningRules.IsLate(convention.SignupEnd, nowUtc),
            SignupOpeningRules.IsJuniorOpen(isOpen, convention.JuniorSignupStart, nowUtc),
            convention.SignupStart,
            convention.SignupEnd,
            convention.JuniorSignupStart is DateTime junior ? SignupOpeningRules.CopenhagenToUtc(junior) : null,
            convention.Start,
            convention.End,
            convention.PayByDay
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
public class SignupStatusController(InfosysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock)
    : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SignupStatusDto>> Get(CancellationToken ct)
    {
        var settings = await ConventionOptions.ReadSettingsAsync(db, ct);
        return Ok(SignupSettingsController.ToStatusDto(
            settings?.IsOpen ?? false,
            ConventionOptions.Resolve(convention.Value, settings),
            clock.GetUtcNow().UtcDateTime
        ));
    }
}
