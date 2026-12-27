namespace Fastasys.ApiService.Modules.Activities.Contracts;

public sealed record ScenarioCandidateFact
{
    public int Id { get; init; }
    public required string Title { get; init; }
    public required string TitleEnglish { get; init; }
}

public sealed record ScenarioSessionFact
{
    public int Id { get; init; }
    public int ActivityId { get; init; }
    public required string Title { get; init; }
    public required string TitleEnglish { get; init; }
    public DateTime StartTime { get; init; }
    public DateTime EndTime { get; init; }
}

public interface IScenarioVotingFacts
{
    // Composable read facts in the caller's scoped database query, not tracked activity entities.
    IQueryable<ScenarioSessionFact> Sessions(bool includeCancelled = false, DateTime? endedBy = null);
    IQueryable<ScenarioCandidateFact> Candidates();
}
