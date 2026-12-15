using System.Security.Claims;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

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
public class SignupResetController(FastasysDbContext db, ILogger<SignupResetController> logger) : ControllerBase
{
    public const string NotConfirmed = "not_confirmed";

    [HttpPost]
    public async Task<ActionResult<ResetSignupResultDto>> Reset(ResetSignupDto values, CancellationToken ct)
    {
        // The previous system: "Not resetting as you did not confirm"
        if (!values.Confirm)
            return BadRequest(new { error = NotConfirmed });

        // What the database doesn't remove with the participants: the run seats (restricted), the hero force shifts
        // (no foreign key), the signups that never became a participant, and the shop's sales, which are kept without
        // the participant. The previous system deleted the seats, the shifts and the signups too; it didn't touch the sales.
        db.RunSeats.RemoveRange(await db.RunSeats.ToListAsync(ct));
        db.HeroForceShiftParticipants.RemoveRange(await db.HeroForceShiftParticipants.ToListAsync(ct));
        var submissions = await db.SignupSubmissions.ToListAsync(ct);
        db.SignupSubmissions.RemoveRange(submissions);
        foreach (var sale in await db.Sales.Where(sale => sale.ParticipantId != null).ToListAsync(ct))
        {
            sale.ParticipantId = null;
        }

        // The database's cascade delete removes the rest with them: tickets, signup wishes, meals with their
        // handouts and offers, wear orders, hero force availability, ID photos, payments and board game loans.
        // New participants are numbered from 1 again (ParticipantRules.LowestFreeId), as after the previous system's
        // "AUTO_INCREMENT = 1".
        var participants = await db.Participants.ToListAsync(ct);
        db.Participants.RemoveRange(participants);

        // One save, so it all happens or none of it (the previous system ran one DELETE after the other)
        await db.SaveChangesAsync(ct);

        logger.LogWarning(
            "Signup reset by user {UserId}: {Participants} participants and {Submissions} signup submissions deleted",
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            participants.Count,
            submissions.Count
        );
        return Ok(new ResetSignupResultDto(participants.Count, submissions.Count));
    }
}
