using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.ReadProjections.Participants;

internal sealed class ArrivalFacts(FastasysDbContext db, IParticipantTicketFacts ticketFacts, IPaymentPriceFacts prices) : IArrivalFacts
{
    public async Task<decimal> CheckInTotalAsync(int participantId, CancellationToken ct)
    {
        var participant = await db.Participants.FindAsync([participantId], ct);
        return (await prices.ReadAsync(participantId, participant!.OriginalPrice ?? 0, participant.FinancialSupport, participant.OrganizerAreaId, participant.GameActivityId, ct)).CheckInTotal;
    }

    public Task<bool> SleepsOnPremisesAsync(int participantId, CancellationToken ct) =>
        ticketFacts.SleepsOnPremisesAsync(participantId, ct);
}
