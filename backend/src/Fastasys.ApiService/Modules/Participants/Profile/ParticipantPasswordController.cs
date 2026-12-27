using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Participants.Profile;

// The new password, shown once
public record ParticipantPasswordDto(string Password);

/// <summary>
/// "Nyt kodeord" on the participant page (agreed 2026-12-07): gives the participant a new 6-digit password and shows it
/// once to the staff member, who passes it on. The previous system had no such button; staff read the plain-text password on the
/// character sheet, which Fastasys can't (it keeps only a hash). An earlier lock after wrong tries is lifted.
/// </summary>
[ApiController]
[Route("api/participants/{participantId:int}/password")]
[Authorize(Policy = "ParticipantManagement")]
[AuditChanges]
public class ParticipantPasswordController(FastasysDbContext db, ILogger<ParticipantPasswordController> logger)
    : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ParticipantPasswordDto>> Create(int participantId, CancellationToken ct)
    {
        var participant = await db.Participants.FindAsync([participantId], ct);
        if (participant == null)
        {
            return NotFound(new { message = "Participant not found" });
        }

        var password = ParticipantPasswords.Renew(participant);
        participant.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Participant {ParticipantId} got a new password from user {UserId}",
            participantId,
            CurrentUserId()
        );

        return Ok(new ParticipantPasswordDto(password));
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
