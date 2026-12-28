namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

public sealed record ParticipantHeroShiftFact(string Title, int ParticipantCount, int Capacity, DateTime Start,
    DateTime End, DateTime? Arrival, string MeetingPlace);

public interface IHeroShiftFacts
{
    Task<IReadOnlyList<ParticipantHeroShiftFact>> ReadParticipantShiftsAsync(int participantId, CancellationToken ct);
}
