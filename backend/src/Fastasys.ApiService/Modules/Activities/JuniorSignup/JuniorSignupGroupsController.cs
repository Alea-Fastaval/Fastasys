using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Activities.JuniorSignup;

[ApiController]
[Route("api/activities/{activityId:int}/junior-signup-groups")]
[Authorize]
[AuditChanges]
public sealed class JuniorSignupGroupsController(IJuniorSignupGroupOperations groups, IJuniorSignupDaySettings settings) : ControllerBase
{
    [HttpGet]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.ActivityId)]
    public async Task<ActionResult<IReadOnlyList<JuniorSignupDayDto>>> Read(int activityId, CancellationToken ct)
    {
        var result = await groups.ReadAsync(activityId, await settings.ReadAsync(ct), ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("automatic")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.ActivityId)]
    public async Task<IActionResult> SetAutomatic(int activityId, JuniorSignupModeDraft draft, CancellationToken ct)
    {
        await using var lease = await settings.AcquireWriteLeaseAsync(ct);
        return Map(await groups.SetAutomaticAsync(activityId, draft.Enabled, await settings.ReadAsync(ct), ct));
    }

    [HttpPut("{day}")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.ActivityId)]
    public async Task<IActionResult> Save(int activityId, DateOnly day, JuniorSignupDayDraft draft, CancellationToken ct)
    {
        await using var lease = await settings.AcquireWriteLeaseAsync(ct);
        return Map(await groups.SaveAsync(activityId, day, draft, await settings.ReadAsync(ct), ct));
    }

    [HttpDelete("{day}")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.ActivityId)]
    public async Task<IActionResult> Remove(int activityId, DateOnly day, CancellationToken ct)
    {
        await using var lease = await settings.AcquireWriteLeaseAsync(ct);
        return Map(await groups.RemoveAsync(activityId, day, await settings.ReadAsync(ct), ct));
    }

    private IActionResult Map(JuniorSignupGroupResult result) => result.Status switch
    {
        JuniorSignupGroupStatus.Saved => NoContent(),
        JuniorSignupGroupStatus.NotFound => NotFound(),
        JuniorSignupGroupStatus.Invalid => BadRequest(new { code = result.Code }),
        _ => Conflict(new { code = result.Code }),
    };
}
