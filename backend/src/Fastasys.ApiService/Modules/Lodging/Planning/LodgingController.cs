using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Lodging.Assignments;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Lodging.Groups;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Lodging.Planning;

[ApiController]
[Authorize]
[Route("api/lodging")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LodgingController(LodgingQueries queries, SaveLodgingAssignments assignments, ApplyDefaultLodging defaults, ChangeLodgingGroup groups) : ControllerBase
{
    public sealed record AssignmentChanges(LodgingAssignmentDto[]? Changes);
    public sealed record GroupChanges(int[]? ParticipantIds, bool AllowMerge = false);

    [HttpGet]
    public async Task<ActionResult<LodgingSnapshot>> GetPlanner(CancellationToken ct)
    {
        if (!LodgingAccess.MayView(User)) return Forbid();
        return await queries.ReadPlannerAsync(ct);
    }

    [HttpGet("conflicts")]
    public async Task<ActionResult<LodgingConflict[]>> GetConflicts(CancellationToken ct)
    {
        if (!LodgingAccess.MayView(User)) return Forbid();
        return await queries.ReadConflictsAsync(ct);
    }

    [HttpPut("assignments")]
    [AuditChanges]
    public async Task<ActionResult<LodgingSnapshot>> UpdateAssignments(AssignmentChanges request, CancellationToken ct)
    {
        if (!LodgingAccess.MayEdit(User)) return Forbid();
        return Map(await assignments.ExecuteAsync(request.Changes, ct));
    }

    [HttpPost("defaults")]
    [AuditChanges]
    public async Task<ActionResult<LodgingSnapshot>> ApplyDefaults(CancellationToken ct)
    {
        if (!LodgingAccess.MayEdit(User)) return Forbid();
        return Map(await defaults.ExecuteAsync(ct));
    }

    [HttpPost("groups")]
    public async Task<ActionResult<LodgingSnapshot>> LinkGroup(GroupChanges request, CancellationToken ct)
    {
        if (!LodgingAccess.MayEdit(User)) return Forbid();
        return Map(await groups.LinkAsync(request.ParticipantIds, request.AllowMerge, ct));
    }

    [HttpDelete("groups/members/{participantId:int}")]
    public async Task<ActionResult<LodgingSnapshot>> UnlinkGroup(int participantId, CancellationToken ct)
    {
        if (!LodgingAccess.MayEdit(User)) return Forbid();
        return Map(await groups.UnlinkAsync(participantId, ct));
    }

    private ActionResult<LodgingSnapshot> Map(LodgingWriteResult result)
    {
        if (result.Status == LodgingWriteStatus.Saved) return result.Snapshot!;
        if (result.Assignment is { } item)
            return BadRequest(new { code = result.Code, item.ParticipantId, item.Date, item.RoomId });
        if (result.Conflicts is { } conflicts)
            return Conflict(new { code = result.Code, conflicts });
        return result.Status == LodgingWriteStatus.Invalid
            ? BadRequest(new { code = result.Code })
            : Conflict(new { code = result.Code });
    }
}
