namespace Fastasys.ApiService.Modules.Tickets.Contracts;

public interface IParticipantTicketFacts
{
    Task<IReadOnlyList<TicketPriceFact>> ReadPricesAsync(int participantId, CancellationToken ct);
    Task<IReadOnlyDictionary<int, decimal>> ReadActiveChargesAsync(CancellationToken ct);
    Task<bool> SleepsOnPremisesAsync(int participantId, CancellationToken ct);
}
