using Fastasys.ApiService.Modules.Activities.Contracts;
using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

public sealed record InspectScenarioBallot([Required, StringLength(40)] string Code);
public sealed record CastScenarioBallot([Required, StringLength(40)] string Code, [Required] bool? Choice);
public sealed record IssueScenarioBallots(int ScheduleId, [Range(1, 200)] int Count, DateTimeOffset ExpiresAt);

[ApiController]
[Route("api/scenario-voting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize]
public sealed class ScenarioVotingController(FastasysDbContext db, TimeProvider clock) : ControllerBase
{
    public const string JudgePrivilege = "scenario_vote_jury";

    [HttpGet("sessions")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Sessions(CancellationToken ct)
    {
        var rows = await db.Schedules.AsNoTracking()
            .Where(s => s.Activity.Type == ActivityType.Scenario && s.CancelledAt == null)
            .OrderBy(s => s.StartTime).ThenBy(s => s.Activity.Title)
            .Select(s => new { s.Id, s.Activity.Title, s.Activity.TitleEnglish, s.StartTime, s.EndTime })
            .ToListAsync(ct);
        return Ok(rows);
    }

    [HttpPost("issue")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Issue(IssueScenarioBallots request, CancellationToken ct)
    {
        var schedule = await db.Schedules.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == request.ScheduleId && s.Activity.Type == ActivityType.Scenario && s.CancelledAt == null, ct);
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
            .Select(ballot => new { ballot.Schedule.Activity.Title, ballot.Schedule.Activity.TitleEnglish })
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
        var rows = await db.Activities.AsNoTracking()
            .Where(a => a.Type == ActivityType.Scenario).OrderBy(a => a.Title).ThenBy(a => a.Id)
            .Select(a => new
            {
                a.Id,
                a.Title,
                a.TitleEnglish,
                Issued = db.ScenarioBallots.Count(b => b.Schedule.ActivityId == a.Id),
                Yes = db.ScenarioBallots.Count(b => b.Schedule.ActivityId == a.Id && b.Choice == true),
                No = db.ScenarioBallots.Count(b => b.Schedule.ActivityId == a.Id && b.Choice == false),
            })
            .ToListAsync(ct);
        return Ok(rows);
    }

    private IQueryable<ScenarioBallot> Available(string hash, DateTimeOffset now) =>
        db.ScenarioBallots.Where(b => b.CodeHash == hash && b.CastAt == null && b.ExpiresAt > now
            && b.Schedule.Activity.Type == ActivityType.Scenario && b.Schedule.CancelledAt == null && b.Schedule.EndTime <= now.UtcDateTime && !b.Schedule.AdditionalBlocks.Any(block => block.EndTime > now.UtcDateTime));
}
