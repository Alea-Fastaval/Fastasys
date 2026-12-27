using Fastasys.ApiService.Modules.Signup.Contracts;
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

namespace Fastasys.ApiService.Modules.Signup.Settings;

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
    SignupSettingsOperations operations,
    ILogger<SignupSettingsController> logger
) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SignupSettingsDto>> Get(CancellationToken ct)
    {
        return Ok(await operations.ReadAsync(ct));
    }

    [HttpPut("dates")]
    public async Task<ActionResult<SignupSettingsDto>> UpdateDates(UpdateSignupDatesDto values, CancellationToken ct)
    {
        var result = await operations.SaveAsync(values, ct);
        if (result.Outcome == SignupDateOutcome.Invalid) return BadRequest(new { code = result.Code });
        if (result.Outcome == SignupDateOutcome.Stale) return Conflict(new { code = result.Code });
        logger.LogInformation("Signup dates updated by user {UserId}", User.FindFirstValue(ClaimTypes.NameIdentifier));
        return Ok(result.Settings);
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
        return Ok(SignupStatusReader.ToStatusDto(
            settings,
            convention.Value,
            clock.GetUtcNow().UtcDateTime
        ));
    }
}
