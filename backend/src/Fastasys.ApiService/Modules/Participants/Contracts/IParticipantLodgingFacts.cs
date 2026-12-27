namespace Fastasys.ApiService.Modules.Participants.Contracts;

public sealed record ParticipantLodgingFact(int Id, string Name, int? Age, string? Notes, string? SignupNote,
    string[] PreferredRoomTypes, bool IsAnnulled);

public interface IParticipantLodgingFacts
{
    Task<IReadOnlyList<ParticipantLodgingFact>> ReadPlanningPeopleAsync(int[] participantIds, int[] assignedParticipantIds, DateOnly firstNight, CancellationToken ct);
}
