namespace Fastasys.ApiService.Modules.Tickets.Contracts;

public record SleepingTicketFact(int ParticipantId, DateOnly Day, bool FullEdition);

public interface ITicketLodgingFacts
{
    Task<bool> HasLastNightTicketAsync(DateOnly day, CancellationToken ct);
    Task<IReadOnlyList<SleepingTicketFact>> ReadSleepingTicketsAsync(DateOnly start, DateOnly checkout,
        DateOnly lastNight, int? participantId, CancellationToken ct);
}
