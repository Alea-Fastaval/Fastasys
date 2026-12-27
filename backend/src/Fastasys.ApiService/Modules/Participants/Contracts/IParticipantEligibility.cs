namespace Fastasys.ApiService.Modules.Participants.Contracts;

public record ActiveParticipantFact(int Id, string Name);

public interface IParticipantEligibility
{
    Task<bool> ExistsAsync(int participantId, CancellationToken ct);
    Task<ActiveParticipantFact?> ReadActiveIdentityAsync(int participantId, CancellationToken ct);
    Task<bool> IsActiveAsync(int participantId, CancellationToken ct);
    Task<int> CountActiveAsync(IReadOnlyCollection<int> participantIds, CancellationToken ct);
}
