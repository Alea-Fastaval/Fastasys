using Fastasys.Modules.Voting.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Voting.Scenario;

[ApiController]
[Route("api/scenario-voting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize]
public sealed class ScenarioVotingController(IScenarioVoting voting) : ControllerBase
{
    public const string JudgePrivilege = "scenario_vote_jury";

    [HttpGet("sessions")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Sessions(CancellationToken ct) =>
        Ok((await voting.SessionsAsync(ct)).Select(s => new { s.Id, s.Title, s.TitleEnglish, s.StartTime, s.EndTime }));

    [HttpPost("issue")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Issue(IssueScenarioBallots request, CancellationToken ct)
    {
        var result = await voting.IssueAsync(request, ct);
        return result.Outcome switch
        {
            VoteOutcome.Recorded => Ok(new { codes = result.Codes }),
            VoteOutcome.Invalid => BadRequest(new { code = "invalidBatch" }),
            _ => NotFound()
        };
    }

    [HttpPost("inspect")]
    [AllowAnonymous]
    public async Task<IActionResult> Inspect(InspectScenarioBallot input, CancellationToken ct) =>
        await voting.InspectAsync(input, ct) is { } candidate ? Ok(candidate) : NotFound();

    [HttpPost("cast")]
    [AllowAnonymous]
    public async Task<IActionResult> Cast(CastScenarioBallot input, CancellationToken ct) =>
        (await voting.CastAsync(input, ct)) switch
        {
            VoteOutcome.Recorded => NoContent(),
            VoteOutcome.Invalid => BadRequest(),
            _ => NotFound()
        };

    [HttpGet("results")]
    public async Task<IActionResult> Results(CancellationToken ct)
    {
        if (!User.IsInRole("Admin") && !User.HasClaim("privilege", JudgePrivilege)) return Forbid();
        return Ok(await voting.ResultsAsync(ct));
    }
}
