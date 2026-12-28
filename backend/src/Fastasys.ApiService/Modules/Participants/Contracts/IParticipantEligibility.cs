namespace Fastasys.ApiService.Modules.Participants.Contracts;

public record ActiveParticipantFact(int Id, string Name);

public sealed record ParticipantIdentityMatch(int Id, string Name);

public sealed record ParticipantHandoutFact(int Id, string Name, string CategoryName, bool IsAnnulled, bool IsCheckedIn);

public interface IParticipantEligibility
{
    Task<ParticipantHandoutFact?> ReadHandoutIdentityAsync(int participantId, CancellationToken ct);
    Task<IReadOnlyList<ParticipantIdentityMatch>> SearchIdentityAsync(string term, CancellationToken ct);
    Task<bool> ExistsAsync(int participantId, CancellationToken ct);
    Task<ActiveParticipantFact?> ReadActiveIdentityAsync(int participantId, CancellationToken ct);
    Task<IReadOnlyList<ActiveParticipantFact>> ReadActiveIdentitiesAsync(int[] participantIds, CancellationToken ct);
    Task<bool> IsActiveAsync(int participantId, CancellationToken ct);
    Task<int> CountAllAsync(CancellationToken ct);
    Task<int> CountActiveAsync(IReadOnlyCollection<int> participantIds, CancellationToken ct);
}
