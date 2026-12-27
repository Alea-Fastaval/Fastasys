namespace Fastasys.ApiService.Modules.Participants.Contracts;

public interface IArrivalFacts
{
    Task<decimal> CheckInTotalAsync(int participantId, CancellationToken ct);
    Task<bool> SleepsOnPremisesAsync(int participantId, CancellationToken ct);
}
