using Fastasys.ApiService.Services;
using Fastasys.ApiService.Workflows.Signup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fastasys.ApiService.Modules.Signup.Public;

[ApiController]
[Route("api/signup/code-recovery")]
[AllowAnonymous]
[EnableCors(SignupClientOptions.CorsPolicy)]
[EnableRateLimiting(SignupClientOptions.RecoveryRateLimit)]
[TypeFilter(typeof(RequirePublicSignupRelease))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(4096)]
public sealed class SignupCodeRecoveryController(SignupCodeRecovery recovery) : ControllerBase
{
    public sealed record RecoveryRequest(int ParticipantId, string? Email);
    public sealed record RedemptionRequest(string? Token);

    [HttpPost("request")]
    public async Task<IActionResult> RequestCode(RecoveryRequest request, CancellationToken ct)
    {
        await recovery.RequestAsync(request.ParticipantId, request.Email, ct);
        return Accepted();
    }

    // GET/link scanners never consume a challenge; only an explicit POST can rotate the code.
    [HttpPost("redeem")]
    [EnableRateLimiting(SignupClientOptions.RecoveryRedeemRateLimit)]
    public async Task<IActionResult> RedeemCode(RedemptionRequest request, CancellationToken ct)
    {
        if (await recovery.RedeemAsync(request.Token, ct) is not { } result) return BadRequest();
        return Ok(result);
    }
}
