using Fastasys.ApiService.Modules.Signup.Contracts;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fastasys.ApiService.Modules.Signup.Review;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StaffSignupReviewRequest(JsonObject? Signup, string? Lang);

[ApiController]
[Authorize(Policy = "SignupManagement")]
[Route("api/management/signup-form/preview/review")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
public sealed class StaffSignupReviewController(SignupEvaluation evaluation, SignupStatusReader statusReader,
    TimeProvider clock) : ControllerBase
{
    // Staff may rehearse the configured full form before opening day. This action only
    // evaluates the supplied fictional draft; it creates no token, participant, mail or payment.
    [HttpPost]
    public async Task<ActionResult<SignupSubmitResultDto>> Review(StaffSignupReviewRequest request, CancellationToken ct)
    {
        if (request.Signup is null || request.Lang is not ("da" or "en")) return BadRequest();
        var status = ForPreview(await statusReader.ReadAsync(ct));
        var (result, _) = await evaluation.EvaluateAsync(request.Signup, request.Lang, status, null,
            clock.GetUtcNow().UtcDateTime, ct);
        return Ok(result);
    }

    internal static SignupStatusDto ForPreview(SignupStatusDto status) => status with
    {
        IsSignupOpen = true,
        IsLateSignup = false,
        IsJuniorSignupOpen = true,
        IsSignupFinished = false,
    };
}
