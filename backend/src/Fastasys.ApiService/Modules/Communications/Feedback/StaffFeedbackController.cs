using System.Security.Claims;
using System.Threading.RateLimiting;
using Fastasys.Modules.Communications.Contracts;
using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fastasys.ApiService.Modules.Communications.Feedback;

[ApiController]
[Route("api/feedback")]
[Authorize]
[EnableRateLimiting(StaffFeedbackRateLimit.Policy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StaffFeedbackController(IStaffFeedbackSender sender, FastasysDbContext db) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(32768)]
    public async Task<IActionResult> Send([FromBody] StaffFeedbackRequest request, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId && u.IsActive)
            .Select(u => new { u.FirstName, u.LastName, u.Username }).SingleOrDefaultAsync(ct);
        if (user is null)
            return Forbid();

        var name = $"{user.FirstName} {user.LastName}".Trim();
        return (await sender.SendAsync(request, string.IsNullOrWhiteSpace(name) ? user.Username : name, ct)) switch
        {
            StaffFeedbackResult.Sent => NoContent(),
            StaffFeedbackResult.Invalid => BadRequest(new { code = "invalidFeedback" }),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable, new { code = "feedbackUnavailable" })
        };
    }
}

internal static class StaffFeedbackRateLimit
{
    public const string Policy = "staff-feedback";

    public static IServiceCollection AddStaffFeedbackRateLimit(this IServiceCollection services) =>
        services.AddRateLimiter(options => options.AddPolicy(Policy, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 3,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                })));
}
