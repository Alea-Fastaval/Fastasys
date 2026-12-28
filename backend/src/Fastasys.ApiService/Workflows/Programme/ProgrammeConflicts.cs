namespace Fastasys.ApiService.Workflows.Programme;

public readonly record struct ProgrammeWindow(DateTime Start, DateTime End)
{
    public bool Overlaps(ProgrammeWindow other) => Start < other.End && other.Start < End;
}

public sealed record HeroBlocker(int ParticipantId, string ParticipantName, int ShiftId, string Title, DateTime Arrival, DateTime End);

public interface IHeroAssignmentPeriods
{
    Task<IReadOnlyList<HeroBlocker>> ReadAsync(int[] participantIds, CancellationToken ct);
}

public sealed class ProgrammeConflicts(IHeroAssignmentPeriods hero)
{
    public async Task<IReadOnlyList<HeroBlocker>> FindHeroBlockersAsync(
        int[] participantIds, IReadOnlyCollection<ProgrammeWindow> windows, CancellationToken ct = default, int? exceptShift = null)
    {
        if (participantIds.Length == 0 || windows.Count == 0) return [];
        return (await hero.ReadAsync(participantIds, ct))
            .Where(blocker => blocker.ShiftId != exceptShift && windows.Any(window => window.Overlaps(new(blocker.Arrival, blocker.End))))
            .ToArray();
    }
}
