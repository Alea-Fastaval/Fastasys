using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.ReadProjections.Participants;

internal sealed class ArrivalFacts(FastasysDbContext db, IParticipantTicketFacts ticketFacts, IParticipantFoodPriceFacts foodFacts, IWearOrderFacts wearFacts) : IArrivalFacts
{
    public async Task<decimal> CheckInTotalAsync(int participantId, CancellationToken ct)
    {
        var participant = await db.Participants.FindAsync([participantId], ct);
        return (await ParticipantPrices.LoadAsync(db, participant!, ticketFacts, foodFacts, wearFacts)).CheckInTotal;
    }

    public Task<bool> SleepsOnPremisesAsync(int participantId, CancellationToken ct) =>
        ticketFacts.SleepsOnPremisesAsync(participantId, ct);
}
