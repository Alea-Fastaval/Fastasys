using Fastasys.ApiService.Modules.Activities.Authorization;
using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities.Settings;

public record ActivitySettingsDto
{
    [Range(0, 1000)]
    public required int SmallKarma { get; init; }

    [Range(0, 1000)]
    public required int MediumKarma { get; init; }

    [Range(0, 1000)]
    public required int BigKarma { get; init; }
}

[ApiController]
[Route("api/management/activity-settings")]
public class ActivitySettingsController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "ActivitySettingsManagement")]
    public Task<ActionResult<ActivitySettingsDto>> Get(CancellationToken ct) => ReadDefaults(ct);

    [HttpGet("~/api/activities/karma-defaults")]
    [Authorize(Policy = TeamPlacementAccess.Policy)]
    public Task<ActionResult<ActivitySettingsDto>> Defaults(CancellationToken ct) => ReadDefaults(ct);

    private async Task<ActionResult<ActivitySettingsDto>> ReadDefaults(CancellationToken ct)
    {
        var settings = await db
            .ActivitySettings.AsNoTracking()
            .SingleOrDefaultAsync(settings => settings.Id == ActivitySettings.SingletonId, ct)
            ?? new ActivitySettings();
        return Ok(ToDto(settings));
    }

    [HttpPut]
    [Authorize(Policy = "ActivitySettingsManagement")]
    public async Task<ActionResult<ActivitySettingsDto>> Update(ActivitySettingsDto values, CancellationToken ct)
    {
        var settings = await db.ActivitySettings.SingleOrDefaultAsync(
            settings => settings.Id == ActivitySettings.SingletonId,
            ct
        );
        if (settings == null)
        {
            settings = new ActivitySettings();
            db.ActivitySettings.Add(settings);
        }
        settings.SmallKarma = values.SmallKarma;
        settings.MediumKarma = values.MediumKarma;
        settings.BigKarma = values.BigKarma;
        await db.SaveChangesAsync(ct);
        return Ok(ToDto(settings));
    }

    private static ActivitySettingsDto ToDto(ActivitySettings settings) =>
        new()
        {
            SmallKarma = settings.SmallKarma,
            MediumKarma = settings.MediumKarma,
            BigKarma = settings.BigKarma,
        };
}
