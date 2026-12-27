namespace Fastasys.ApiService.Modules.Tickets.Contracts;

public record TicketAccountingFact(TicketKind Kind, string Name, int Quantity, decimal Amount);

public interface IParticipantTicketFacts
{
    Task<IReadOnlyList<TicketPriceFact>> ReadPricesAsync(int participantId, CancellationToken ct);
    Task<IReadOnlyList<TicketAccountingFact>> ReadAccountingAsync(CancellationToken ct);
    Task<IReadOnlyDictionary<int, decimal>> ReadActiveChargesAsync(CancellationToken ct);
    Task<bool> SleepsOnPremisesAsync(int participantId, CancellationToken ct);
}
