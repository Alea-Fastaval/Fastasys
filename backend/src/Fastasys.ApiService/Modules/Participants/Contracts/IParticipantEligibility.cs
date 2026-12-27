namespace Fastasys.ApiService.Modules.Participants.Contracts;

public interface IParticipantEligibility
{
    Task<bool> IsActiveAsync(int participantId, CancellationToken ct);
    Task<int> CountActiveAsync(IReadOnlyCollection<int> participantIds, CancellationToken ct);
}
