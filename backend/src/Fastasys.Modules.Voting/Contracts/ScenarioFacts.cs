namespace Fastasys.Modules.Voting.Contracts;

internal sealed record ScenarioCandidateFact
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
