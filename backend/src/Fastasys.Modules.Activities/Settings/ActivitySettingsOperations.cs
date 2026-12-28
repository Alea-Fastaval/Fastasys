using Fastasys.Modules.Activities.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities.Settings;

public interface IActivitySettingsOperations
{
    Task<ActivitySettingsDto> ReadDefaults(CancellationToken ct);
    Task<ActivitySettingsDto> Update(ActivitySettingsDto values, CancellationToken ct);
}

internal sealed class ActivitySettingsOperations(ActivitiesDbContext db) : IActivitySettingsOperations
{
    public async Task<ActivitySettingsDto> ReadDefaults(CancellationToken ct)
    {
        var settings = await db
            .ActivitySettings.AsNoTracking()
            .SingleOrDefaultAsync(settings => settings.Id == ActivitySettings.SingletonId, ct)
            ?? new ActivitySettings();
        return ToDto(settings);
    }

    public async Task<ActivitySettingsDto> Update(ActivitySettingsDto values, CancellationToken ct)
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
        return ToDto(settings);
    }

    private static ActivitySettingsDto ToDto(ActivitySettings settings) =>
        new()
        {
            SmallKarma = settings.SmallKarma,
            MediumKarma = settings.MediumKarma,
            BigKarma = settings.BigKarma,
        };
}
