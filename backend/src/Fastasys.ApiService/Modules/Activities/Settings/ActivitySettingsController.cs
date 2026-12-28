using Fastasys.ApiService.Modules.Activities.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Activities.Settings;

[ApiController]
[Route("api/management/activity-settings")]
public class ActivitySettingsController(IActivitySettingsOperations settings) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "ActivitySettingsManagement")]
    public async Task<ActionResult<ActivitySettingsDto>> Get(CancellationToken ct) => Ok(await settings.ReadDefaults(ct));

    [HttpGet("~/api/activities/karma-defaults")]
    [Authorize(Policy = TeamPlacementAccess.Policy)]
    public async Task<ActionResult<ActivitySettingsDto>> Defaults(CancellationToken ct) => Ok(await settings.ReadDefaults(ct));

    [HttpPut]
    [Authorize(Policy = "ActivitySettingsManagement")]
    public async Task<ActionResult<ActivitySettingsDto>> Update(ActivitySettingsDto values, CancellationToken ct) => Ok(await settings.Update(values, ct));
}
