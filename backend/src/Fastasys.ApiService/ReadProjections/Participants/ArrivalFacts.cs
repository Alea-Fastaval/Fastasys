using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Participants;

internal sealed class ArrivalFacts(FastasysDbContext db) : IArrivalFacts
{
    public async Task<decimal> CheckInTotalAsync(int participantId, CancellationToken ct)
    {
        var participant = await db.Participants.FindAsync([participantId], ct);
        return (await ParticipantPrices.LoadAsync(db, participant!)).CheckInTotal;
    }

    public Task<bool> SleepsOnPremisesAsync(int participantId, CancellationToken ct) =>
        db.ParticipantTickets.AnyAsync(t => t.ParticipantId == participantId && t.TicketType.Kind == TicketKind.Sleeping, ct);
}
