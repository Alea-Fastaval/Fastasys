using System.ComponentModel.DataAnnotations;

namespace Fastasys.ApiService.Modules.Voting.Scenario;

public sealed record InspectScenarioBallot([Required, StringLength(40)] string Code);
public sealed record CastScenarioBallot([Required, StringLength(40)] string Code, [Required] bool? Choice);
public sealed record IssueScenarioBallots(int ScheduleId, [Range(1, 200)] int Count, DateTimeOffset ExpiresAt);
