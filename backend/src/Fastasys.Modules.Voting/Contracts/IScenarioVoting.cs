using Fastasys.ApiService.Modules.Voting.Scenario;

namespace Fastasys.Modules.Voting.Contracts;

public enum VoteOutcome { Recorded, NotFound, Invalid }
public record IssuedBallots(VoteOutcome Outcome, string[]? Codes = null);
public record ScenarioTitle(string Title, string TitleEnglish);
public record ScenarioVotingResult(int Id, string Title, string TitleEnglish, int Issued, int Yes, int No);

public interface IScenarioVoting
{
    Task<IReadOnlyList<ScenarioSessionFact>> SessionsAsync(CancellationToken ct);
    Task<IssuedBallots> IssueAsync(IssueScenarioBallots request, CancellationToken ct);
    Task<ScenarioTitle?> InspectAsync(InspectScenarioBallot input, CancellationToken ct);
    Task<VoteOutcome> CastAsync(CastScenarioBallot input, CancellationToken ct);
    Task<IReadOnlyList<ScenarioVotingResult>> ResultsAsync(CancellationToken ct);
}
