using Fastasys.ApiService.Modules.Activities.Contracts;
using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Voting.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Voting.Scenario;

public sealed record InspectScenarioBallot([Required, StringLength(40)] string Code);
public sealed record CastScenarioBallot([Required, StringLength(40)] string Code, [Required] bool? Choice);
public sealed record IssueScenarioBallots(int ScheduleId, [Range(1, 200)] int Count, DateTimeOffset ExpiresAt);

[ApiController]
[Route("api/scenario-voting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize]
public sealed class ScenarioVotingController(FastasysDbContext db, TimeProvider clock, IScenarioVotingFacts activities) : ControllerBase
{
    public const string JudgePrivilege = "scenario_vote_jury";

    [HttpGet("sessions")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Sessions(CancellationToken ct)
    {
        var rows = await activities.Sessions()
            .OrderBy(s => s.StartTime).ThenBy(s => s.Title)
            .Select(s => new { s.Id, s.Title, s.TitleEnglish, s.StartTime, s.EndTime })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpPost("issue")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Issue(IssueScenarioBallots request, CancellationToken ct)
    {
        var schedule = await activities.Sessions().SingleOrDefaultAsync(s => s.Id == request.ScheduleId, ct);
        if (schedule is null) return NotFound();
        var end = new DateTimeOffset(schedule.EndTime, TimeSpan.Zero);
        if (request.Count is < 1 or > 200 || request.ExpiresAt <= clock.GetUtcNow() || request.ExpiresAt <= end
            || request.ExpiresAt > end.AddDays(30))
            return BadRequest(new { code = "invalidBatch" });

        var codes = Enumerable.Range(0, request.Count).Select(_ => ScenarioBallotCode.Generate()).ToArray();
        db.ScenarioBallots.AddRange(codes.Select(code => new ScenarioBallot
        {
            CodeHash = ScenarioBallotCode.Hash(code)!,
            ScheduleId = schedule.Id,
            ExpiresAt = request.ExpiresAt.ToUniversalTime(),
        }));
        await db.SaveChangesAsync(ct);
        // Only this response contains the original codes; they are not recoverable from the database.
        return Ok(new { codes });
    }

    [HttpPost("inspect")]
    [AllowAnonymous]
    public async Task<IActionResult> Inspect(InspectScenarioBallot input, CancellationToken ct)
    {
        var hash = ScenarioBallotCode.Hash(input.Code);
        if (hash is null) return NotFound();
        var candidate = await Available(hash, clock.GetUtcNow()).AsNoTracking()
            .Join(activities.Sessions(), ballot => ballot.ScheduleId, session => session.Id,
                (_, session) => new { session.Title, session.TitleEnglish })
            .SingleOrDefaultAsync(ct);
        return candidate is null ? NotFound() : Ok(candidate);
    }

    [HttpPost("cast")]
    [AllowAnonymous]
    public async Task<IActionResult> Cast(CastScenarioBallot input, CancellationToken ct)
    {
        var hash = ScenarioBallotCode.Hash(input.Code);
        if (hash is null || input.Choice is not { } choice) return BadRequest();
        var now = clock.GetUtcNow();
        var affected = await Available(hash, now).ExecuteUpdateAsync(
            update => update.SetProperty(b => b.Choice, choice).SetProperty(b => b.CastAt, now),
            ct
        );
        return affected == 1 ? NoContent() : NotFound();
    }

    [HttpGet("results")]
    public async Task<IActionResult> Results(CancellationToken ct)
    {
        if (!User.IsInRole("Admin") && !User.HasClaim("privilege", JudgePrivilege)) return Forbid();
        var ballots = db.ScenarioBallots.Join(activities.Sessions(includeCancelled: true),
            ballot => ballot.ScheduleId, session => session.Id, (ballot, session) => new { session.ActivityId, ballot.Choice });
        var rows = await activities.Candidates().OrderBy(a => a.Title).ThenBy(a => a.Id)
            .Select(a => new
            {
                a.Id,
                a.Title,
                a.TitleEnglish,
                Issued = ballots.Count(b => b.ActivityId == a.Id),
                Yes = ballots.Count(b => b.ActivityId == a.Id && b.Choice == true),
                No = ballots.Count(b => b.ActivityId == a.Id && b.Choice == false),
            })
            .ToListAsync(ct);
        return Ok(rows);
    }

    private IQueryable<ScenarioBallot> Available(string hash, DateTimeOffset now)
    {
        var eligible = activities.Sessions(endedBy: now.UtcDateTime);
        return db.ScenarioBallots.Where(b => b.CodeHash == hash && b.CastAt == null && b.ExpiresAt > now
            && eligible.Any(session => session.Id == b.ScheduleId));
    }
}
