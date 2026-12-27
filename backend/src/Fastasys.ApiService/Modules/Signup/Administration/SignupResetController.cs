using Fastasys.ApiService.Workflows.Signup;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.Administration;

public record ResetSignupDto
{
    // The previous system: the checkbox "Ja, jeg er med på det er en one-way street."
    public bool Confirm { get; init; }
}

public record ResetSignupResultDto(int DeletedParticipants, int DeletedSubmissions);

/// <summary>
/// The previous system admin/reset ("Nulstil tilmelding", AdminController::resetSignups): deletes every participant with
/// everything that belongs to them, so a new year's signup starts empty. Only the Admin role may do it, as in the previous system.
/// The signup's open switch, the activities, the ticket types and the other settings are kept.
/// </summary>
[ApiController]
[Route("api/management/signup-reset")]
[Authorize(Roles = "Admin")]
public class SignupResetController(ResetSignupYear reset, ILogger<SignupResetController> logger) : ControllerBase
{
    public const string NotConfirmed = "not_confirmed";

    [HttpPost]
    public async Task<ActionResult<ResetSignupResultDto>> Reset(ResetSignupDto values, CancellationToken ct)
    {
        // The previous system: "Not resetting as you did not confirm"
        if (!values.Confirm)
            return BadRequest(new { error = NotConfirmed });

        var result = await reset.ExecuteAsync(ct);

        logger.LogWarning(
            "Signup reset by user {UserId}: {Participants} participants and {Submissions} signup submissions deleted",
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            result.DeletedParticipants,
            result.DeletedSubmissions
        );
        return Ok(result);
    }
}
