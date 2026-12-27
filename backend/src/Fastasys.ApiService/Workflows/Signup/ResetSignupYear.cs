using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Signup.Administration;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Workflows.Signup;

// Existing explicitly authorized Admin-only edition cleanup. The caller confirms before invoking.
// One save preserves the existing cascades and retention of non-participant sales.
public sealed class ResetSignupYear(FastasysDbContext db)
{
    public async Task<ResetSignupResultDto> ExecuteAsync(CancellationToken ct)
    {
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

        return new(participants.Count, submissions.Count);
    }
}
