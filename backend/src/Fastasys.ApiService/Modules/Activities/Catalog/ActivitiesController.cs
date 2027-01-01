using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Authorization;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Modules.Activities.Schedules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Activities.Catalog;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[AuditChanges]
public partial class ActivitiesController(FastasysDbContext db, ILogger<ActivitiesController> logger, KarmaService karma, IRoomBookingFacts roomFacts,
    IActivityScheduleReferences references, ProgrammeConflicts programmeConflicts, IActivityCatalogOperations catalog, IActivityScheduleWrites scheduleWrites) : ControllerBase
{
    private readonly KarmaService _karma = karma;
    private ActivityAccess? Access => ActivityAccess.Current(ControllerContext.HttpContext);
    private bool MayManageTeams => Access?.Teams ?? TeamPlacementAccess.CanManage(ControllerContext.HttpContext?.User);
    private bool MayReadRoster => Access?.Roster ?? true;

    [HttpGet]
    [ActivityAccess(ActivityAccessMode.View)]
    public async Task<ActionResult<IEnumerable<ActivitySummaryDto>>> GetAll() => Ok(await catalog.ListAsync(Access?.ViewTypes));

    [HttpGet("{id:int}")]
    [ActivityAccess(ActivityAccessMode.View, ActivityResource.Activity)]
    public async Task<ActionResult<ActivityDto>> Get(int id)
    {
        var activity = await catalog.GetAsync(id, MayManageTeams);
        return activity is null ? NotFound(new { message = "Activity not found" }) : Ok(activity);
    }

    [HttpPost]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.CreateActivity)]
    public async Task<ActionResult<ActivityDto>> Create([FromBody] CreateActivityDto dto)
    {
        var result = await catalog.CreateAsync(dto, MayManageTeams);
        if (result.Status != ActivityCatalogStatus.Saved) return BadRequest(new { message = result.Error });
        logger.LogInformation("Activity {ActivityId} created by user {UserId}", result.Value!.Id, CurrentUserId());
        return CreatedAtAction(nameof(Get), new { id = result.Value.Id }, result.Value);
    }

    [HttpPut("{id:int}")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<ActionResult<ActivityDto>> Update(int id, [FromBody] UpdateActivityDto dto)
    {
        var result = await catalog.UpdateAsync(id, dto, MayManageTeams);
        if (result.Status == ActivityCatalogStatus.NotFound) return NotFound(new { message = result.Error });
        if (result.Status != ActivityCatalogStatus.Saved) return BadRequest(new { message = result.Error });
        logger.LogInformation("Activity {ActivityId} updated by user {UserId}", id, CurrentUserId());
        return Ok(result.Value);
    }

    [HttpPatch("{id:int}/karma")]
    [ActivityAccess(ActivityAccessMode.Teams, ActivityResource.Activity)]
    public async Task<ActionResult<UpdateActivityKarmaDto>> UpdateKarma(int id, UpdateActivityKarmaDto dto)
    {
        var result = await catalog.UpdateKarmaAsync(id, dto);
        if (result.Status == ActivityCatalogStatus.NotFound) return NotFound(new { message = result.Error });
        if (result.Status != ActivityCatalogStatus.Saved) return BadRequest(new { message = result.Error });
        if (result.Changed) logger.LogInformation("Activity {ActivityId} karma updated by user {UserId}", id, CurrentUserId());
        return Ok(new UpdateActivityKarmaDto(result.Value!.KarmaType));
    }

    [HttpDelete("{id:int}")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await catalog.DeleteAsync(id);
        if (result.Status == ActivityCatalogStatus.NotFound) return NotFound(new { message = result.Error });
        if (result.Status == ActivityCatalogStatus.Conflict) return Conflict(new { message = result.Error });
        logger.LogInformation("Activity {ActivityId} deleted by user {UserId}", id, CurrentUserId());
        return Ok(new { message = "Activity deleted successfully" });
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
