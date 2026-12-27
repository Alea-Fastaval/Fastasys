using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Workflows.Participants;

// Composition of the existing participant lifecycle cleanup. Providers share this scoped DbContext
// and stage their own removals; only the coordinator commits. Wear cleanup stays at this
// explicit composition seam until those legacy owners are migrated.
public sealed class DeleteParticipant(FastasysDbContext db, IActivityParticipantRemoval activities, IHeroParticipantRemoval heroes, ITicketAssignmentWrites tickets)
{
    public async Task<ProfileWriteResult> ExecuteAsync(int id)
    {
        var participant = await db.Participants.FindAsync(id);
        if (participant == null) return new(ProfileWriteOutcome.NotFound, id, "Participant not found");
        if (!participant.IsAnnulled) return new(ProfileWriteOutcome.Conflict, id, "Only annulled participants can be deleted");
        if (await db.ParticipantBankPayments.AnyAsync(row => row.ParticipantId == id))
            return new(ProfileWriteOutcome.Conflict, id, "Participant has an audited payment history and cannot be deleted.");

        activities.StageRemoval(id);
        db.ParticipantPhotos.RemoveRange(db.ParticipantPhotos.Where(s => s.ParticipantId == id));
        tickets.StageRemoval(id);
        // Meals go with the participant through the database's cascade delete, unchanged.
        db.ParticipantWearOrders.RemoveRange(db.ParticipantWearOrders.Where(o => o.ParticipantId == id));
        heroes.StageRemoval(id);
        db.Participants.Remove(participant);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return new(ProfileWriteOutcome.Conflict, id, "Could not delete the participant"); }
        return new(ProfileWriteOutcome.Saved, id);
    }
}
