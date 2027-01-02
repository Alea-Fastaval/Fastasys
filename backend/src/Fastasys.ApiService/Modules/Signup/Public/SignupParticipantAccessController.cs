using Fastasys.ApiService.Services;
using Fastasys.ApiService.Workflows.Signup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fastasys.ApiService.Modules.Signup.Public;

[ApiController]
[Route("api/signup/access")]
[AllowAnonymous]
[EnableCors(SignupClientOptions.CorsPolicy)]
[EnableRateLimiting(SignupClientOptions.RecoveryRedeemRateLimit)]
[TypeFilter(typeof(RequirePublicSignupRelease))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(4096)]
public sealed class SignupParticipantAccessController(SignupParticipantAccess access) : ControllerBase
{
    public sealed record AccessRequest(string? Token);

    // Link scanner GETs have no side effects; user explicitly POSTs the bearer.
    [HttpPost("redeem")]
    public async Task<IActionResult> Redeem(AccessRequest request, CancellationToken ct)
    {
        if (await access.RedeemAsync(request.Token, ct) is not { } session) return BadRequest();
        return Ok(new { accessSession = session });
    }
}
