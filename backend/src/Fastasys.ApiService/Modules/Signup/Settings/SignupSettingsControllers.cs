using Fastasys.ApiService.Modules.Signup.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fastasys.ApiService.Modules.Signup.Settings;

public record SignupSettingsDto(
    SignupStatusDto Status,
    int DatesRevision,
    DateTime? SignupStartLocal,
    DateTime? JuniorSignupStartLocal,
    int PublicReleaseRevision = 0
);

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

    [HttpPut("public-release")]
    [Authorize(Roles = RequireActiveAdminFilter.Role)]
    [TypeFilter(typeof(RequireActiveAdminFilter))]
    public async Task<ActionResult<SignupSettingsDto>> UpdatePublicRelease(UpdateSignupPublicReleaseDto values, CancellationToken ct)
    {
        var result = await operations.SavePublicReleaseAsync(values, ct);
        if (result.Outcome == SignupDateOutcome.Invalid) return BadRequest(new { code = result.Code });
        if (result.Outcome == SignupDateOutcome.Stale) return Conflict(new { code = result.Code });
        logger.LogInformation("Public signup release changed by user {UserId}: {Enabled}", User.FindFirstValue(ClaimTypes.NameIdentifier), values.Enabled);
        return Ok(result.Settings);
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
public class SignupStatusController(SignupStatusReader reader)
    : ControllerBase
{
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<SignupStatusDto>> Get(CancellationToken ct) => Ok(await reader.ReadAsync(ct));
}
