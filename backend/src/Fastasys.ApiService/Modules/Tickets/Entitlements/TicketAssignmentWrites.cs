using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Tickets.Entitlements;

internal sealed class TicketAssignmentWrites(FastasysDbContext db) : ITicketAssignmentWrites
{
    public async Task StageReplaceAsync(int participantId, IReadOnlyCollection<int> wantedTypeIds, CancellationToken ct)
    {
        var current = await db.ParticipantTickets.Where(t => t.ParticipantId == participantId).ToListAsync(ct);
        StageReplacement(participantId, current, wantedTypeIds);
    }

    public void StageReviewedReplacement(int participantId, IReadOnlyCollection<int> reviewedTypeIds, IReadOnlyCollection<int> wantedTypeIds)
    {
        var reviewed = reviewedTypeIds.ToHashSet();
        var current = db.ParticipantTickets.Local.Where(t => t.ParticipantId == participantId && reviewed.Contains(t.TicketTypeId)).ToList();
        if (current.Count != reviewed.Count) throw new InvalidOperationException("Reviewed ticket rows must be loaded in the caller's scope.");
        StageReplacement(participantId, current, wantedTypeIds);
    }

    private void StageReplacement(int participantId, IReadOnlyCollection<ParticipantTicket> current, IReadOnlyCollection<int> wantedTypeIds)
    {
        var wanted = wantedTypeIds.ToHashSet();
        db.ParticipantTickets.RemoveRange(current.Where(t => !wanted.Contains(t.TicketTypeId)));
        var had = current.Select(t => t.TicketTypeId).ToHashSet();
        db.ParticipantTickets.AddRange(wanted.Where(id => !had.Contains(id)).Order()
            .Select(id => new ParticipantTicket { ParticipantId = participantId, TicketTypeId = id }));
    }

    public void StageRemoval(int participantId) => db.ParticipantTickets.RemoveRange(db.ParticipantTickets.Where(t => t.ParticipantId == participantId));
}
