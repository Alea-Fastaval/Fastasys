using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Persistence;
using Microsoft.EntityFrameworkCore;
using Fastasys.Persistence;

namespace Fastasys.ApiService.Modules.Activities.Catalog;

public enum ActivityCatalogStatus { Saved, Invalid, NotFound, Conflict }
public sealed record ActivityCatalogResult(ActivityCatalogStatus Status, string? Error = null, ActivityDto? Value = null, bool Changed = false);

public interface IActivityCatalogOperations
{
    Task<IReadOnlyList<ActivitySummaryDto>> ListAsync(ActivityType[]? types = null);
    Task<ActivityDto?> GetAsync(int id, bool mayManageTeams, int? programmeYear = null);
    Task<ActivityCatalogResult> CreateAsync(CreateActivityDto dto, bool mayManageTeams, int? programmeYear = null);
    Task<ActivityCatalogResult> UpdateAsync(int id, UpdateActivityDto dto, bool mayManageTeams, int? programmeYear = null);
    Task<ActivityCatalogResult> UpdateKarmaAsync(int id, UpdateActivityKarmaDto dto);
    Task<ActivityCatalogResult> DeleteAsync(int id);
}

internal sealed class ActivityCatalogOperations(ActivitiesDbContext db) : IActivityCatalogOperations
{
    private const int MaxTextLength = 256;
    private const int HighestAllowedAge = 200;
    private const int MaxSignupsLimit = 1000;

    public async Task<IReadOnlyList<ActivitySummaryDto>> ListAsync(ActivityType[]? types = null)
    {
        var now = DateTime.UtcNow;
        var query = db.Activities.AsNoTracking();
        if (types is not null) query = query.Where(a => types.Contains(a.Type));
        var activities = await query
            .Select(a => new ActivitySummaryDto(
                a.Id,
                a.Title,
                a.TitleEnglish,
                a.Type,
                a.IsHidden,
                a.Schedules.Count,
                a.Schedules.Count(s => s.CancelledAt == null && s.StartTime >= now)
            ))
            .ToListAsync();

        // The previous system lists every activity, hidden ones included, sorted with strcmp (byte-wise, case-sensitive).
        // Ordinal comparison gives the same order and avoids depending on the database collation.
        var sorted = activities.OrderBy(a => a.Title, StringComparer.Ordinal).ThenBy(a => a.Id).ToList();

        return sorted;
    }

    public async Task<ActivityDto?> GetAsync(int id, bool mayManageTeams, int? programmeYear = null)
    {
        var activity = await db.Activities.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (activity == null)
            return null;
        return await WithProgrammeAsync(activity, mayManageTeams, programmeYear);
    }

    public async Task<ActivityCatalogResult> CreateAsync(CreateActivityDto dto, bool mayManageTeams, int? programmeYear = null)
    {
        var (isValid, error) = Validate(dto);
        if (!isValid)
            return new(ActivityCatalogStatus.Invalid, error);

        if (dto.ProgrammeVisible is not null && programmeYear is null || dto.ProgrammeVisible == true && dto.Type == ActivityType.System)
            return new(ActivityCatalogStatus.Invalid, "Invalid programme visibility");
        var activity = new Activity();
        Apply(activity, dto, mayManageTeams);

        db.Activities.Add(activity);
        if (dto.ProgrammeVisible == true)
            db.ProgrammePublications.Add(new ProgrammePublication
            {
                Activity = activity,
                FestivalYear = programmeYear!.Value,
                PublishedAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();

        return new(ActivityCatalogStatus.Saved, Value: await WithProgrammeAsync(activity, mayManageTeams, programmeYear));

    }

    public async Task<ActivityCatalogResult> UpdateAsync(int id, UpdateActivityDto dto, bool mayManageTeams, int? programmeYear = null)
    {
        await using var transaction = await PostgresWriteLock.AcquireAsync(db, $"SELECT 1 FROM activities WHERE \"Id\" = {id} FOR UPDATE", CancellationToken.None);
        var activity = await db.Activities.FindAsync(id);
        if (activity == null)
            return new(ActivityCatalogStatus.NotFound, "Activity not found");

        var (isValid, error) = Validate(dto, activity.MaxAge);
        if (!isValid)
            return new(ActivityCatalogStatus.Invalid, error);

        if (dto.ProgrammeVisible is not null && programmeYear is null || dto.ProgrammeVisible == true && dto.Type == ActivityType.System)
            return new(ActivityCatalogStatus.Invalid, "Invalid programme visibility");
        if (dto.Type != ActivityType.Junior && (activity.JuniorSharedSignupPerDay || await db.JuniorSignupGroups.AnyAsync(row => row.ActivityId == id)))
            return new(ActivityCatalogStatus.Conflict, "Remove the Junior signup group before changing activity type");
        Apply(activity, dto, mayManageTeams);
        if (activity.Type == ActivityType.System)
            db.ProgrammePublications.RemoveRange(await db.ProgrammePublications.Where(row => row.ActivityId == id).ToListAsync());
        else if (dto.ProgrammeVisible is bool visible)
        {
            var marker = await db.ProgrammePublications.SingleOrDefaultAsync(row => row.ActivityId == id && row.FestivalYear == programmeYear);
            if (visible && marker is null)
                db.ProgrammePublications.Add(new ProgrammePublication
                {
                    ActivityId = id,
                    FestivalYear = programmeYear!.Value,
                    PublishedAt = DateTimeOffset.UtcNow
                });
            else if (!visible && marker is not null)
                db.ProgrammePublications.Remove(marker);
        }

        if (!await db.TrySaveOptimisticAsync(CancellationToken.None, uniqueViolationIsConflict: true))
            return new(ActivityCatalogStatus.Conflict, "Programme visibility changed");
        if (transaction is not null) await transaction.CommitAsync();
        return new(ActivityCatalogStatus.Saved, Value: await WithProgrammeAsync(activity, mayManageTeams, programmeYear));

    }

    public async Task<ActivityCatalogResult> UpdateKarmaAsync(int id, UpdateActivityKarmaDto dto)
    {
        if (dto.KarmaType is not { } karmaType || !Enum.IsDefined(karmaType))
            return new(ActivityCatalogStatus.Invalid, "Unknown karma type");

        var activity = await db.Activities.FindAsync(id);
        if (activity is null)
            return new(ActivityCatalogStatus.NotFound, "Activity not found");

        var changed = activity.KarmaType != karmaType;
        if (changed)
        {
            activity.KarmaType = karmaType;
            activity.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        return new(ActivityCatalogStatus.Saved, Value: ToDto(activity, true), Changed: changed);
    }

    public async Task<ActivityCatalogResult> DeleteAsync(int id)
    {
        var activity = await db.Activities.FindAsync(id);
        if (activity == null)
            return new(ActivityCatalogStatus.NotFound, "Activity not found");

        if (await db.Schedules.AnyAsync(s => s.ActivityId == id))
        {
            return new(ActivityCatalogStatus.Conflict, "Activity has schedules and cannot be deleted");
        }

        db.Activities.Remove(activity);
        await db.SaveChangesAsync();

        return new(ActivityCatalogStatus.Saved);

    }

    // The previous system only validates in the browser (number inputs with min/max); the same limits are enforced here.
    // Returns whether the input is valid and, if not, why. Invalid input is expected, so it never throws.
    private static (bool IsValid, string Error) Validate(ActivityFieldsDto dto, int? existingMaxAge = null)
    {
        if ((dto.Title?.Length ?? 0) > MaxTextLength)
            return (false, $"Title can be at most {MaxTextLength} characters");
        if ((dto.TitleEnglish?.Length ?? 0) > MaxTextLength)
            return (false, $"English title can be at most {MaxTextLength} characters");
        if ((dto.Author?.Length ?? 0) > MaxTextLength)
            return (false, $"Author can be at most {MaxTextLength} characters");

        if (dto.ContentWarningsDanish?.Length > Activity.ContentWarningsLimit ||
            dto.ContentWarningsEnglish?.Length > Activity.ContentWarningsLimit)
            return (false, $"Content warnings can be at most {Activity.ContentWarningsLimit} characters per language");

        if (!Enum.IsDefined(dto.Type))
            return (false, "Unknown activity type");
        if (!Enum.IsDefined(dto.PlayerLanguage))
            return (false, "Unknown player language");
        if (!Enum.IsDefined(dto.GameMasterLanguage))
            return (false, "Unknown game master language");
        if (dto.KarmaType is { } karmaType && !Enum.IsDefined(karmaType))
            return (false, "Unknown karma type");
        if (!Enum.IsDefined(dto.AutoSignupCategory))
            return (false, "Unknown auto signup category");

        if (dto.MinAge is < 0 or > HighestAllowedAge)
            return (false, $"Minimum age must be between 0 and {HighestAllowedAge}");
        if (dto.MaxAge is < 0 or > HighestAllowedAge)
            return (false, $"Maximum age must be between 0 and {HighestAllowedAge}");
        if (NormalizeAge(dto.MinAge) is { } minimum && NormalizeAge(dto.HasMaxAge ? dto.MaxAge : existingMaxAge) is { } maximum && minimum > maximum)
            return (false, "Minimum age must not exceed maximum age");
        if (dto.MaxSignups is < 0 or > MaxSignupsLimit)
            return (false, $"Max signups must be between 0 and {MaxSignupsLimit}");

        return (true, string.Empty);
    }

    private static void Apply(Activity activity, ActivityFieldsDto dto, bool mayManageTeams)
    {
        activity.Title = dto.Title ?? string.Empty;
        activity.TitleEnglish = dto.TitleEnglish ?? string.Empty;
        activity.Author = dto.Author ?? string.Empty;
        activity.Type = dto.Type;
        activity.DescriptionDanish = dto.DescriptionDanish ?? string.Empty;
        activity.DescriptionEnglish = dto.DescriptionEnglish ?? string.Empty;
        if (dto.TeaserDanish is not null) activity.TeaserDanish = dto.TeaserDanish;
        if (dto.TeaserEnglish is not null) activity.TeaserEnglish = dto.TeaserEnglish;
        // An older client can omit these fields without erasing warnings. Blank explicitly clears them.
        if (dto.ContentWarningsDanish is not null)
            activity.ContentWarningsDanish = NormalizeContentWarnings(dto.ContentWarningsDanish);
        if (dto.ContentWarningsEnglish is not null)
            activity.ContentWarningsEnglish = NormalizeContentWarnings(dto.ContentWarningsEnglish);
        activity.Note = dto.Note ?? string.Empty;
        activity.DurationHours = dto.DurationHours;
        activity.MinPlayersPerTeam = dto.MinPlayersPerTeam;
        activity.MaxPlayersPerTeam = dto.MaxPlayersPerTeam;
        activity.GameMastersPerTeam = dto.GameMastersPerTeam;
        activity.Price = dto.Price;
        activity.MaxSignups = dto.MaxSignups;
        activity.MinAge = NormalizeAge(dto.MinAge);
        if (dto.HasMaxAge)
            activity.MaxAge = NormalizeAge(dto.MaxAge);
        activity.CanSignUp = dto.CanSignUp;
        activity.IsHidden = dto.IsHidden;
        activity.IsRoomExclusive = dto.IsRoomExclusive;
        activity.IsTimeExclusive = dto.IsTimeExclusive;
        activity.IsReplayable = dto.IsReplayable;
        activity.PlayerLanguage = dto.PlayerLanguage;
        activity.GameMasterLanguage = dto.GameMasterLanguage;
        // Older activity forms always sent this field; do not overwrite existing karma on an ordinary edit.
        if (mayManageTeams && dto.KarmaType is { } karmaType)
            activity.KarmaType = karmaType;
        activity.AutoSignupCategory = dto.AutoSignupCategory;
        activity.WordPressId = dto.WordPressId;
        activity.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static string NormalizeContentWarnings(string warnings) =>
        string.Join('\n', warnings.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    // The previous system removes the age requirement when the posted age is empty(), which includes 0
    private static int? NormalizeAge(int? age) => age is null or 0 ? null : age;

    private async Task<ActivityDto> WithProgrammeAsync(Activity activity, bool mayManageTeams, int? year)
    {
        var visible = year is not null && activity.Type != ActivityType.System
            && await db.ProgrammePublications.AnyAsync(row => row.ActivityId == activity.Id && row.FestivalYear == year);
        return ToDto(activity, mayManageTeams) with { ProgrammeYear = year, ProgrammeVisible = visible };
    }

    private static ActivityDto ToDto(Activity a, bool mayManageTeams) =>
        new(
            a.Id,
            a.Title,
            a.TitleEnglish,
            a.Author,
            a.Type,
            a.DescriptionDanish,
            a.DescriptionEnglish,
            a.TeaserDanish,
            a.TeaserEnglish,
            a.Note,
            a.DurationHours,
            a.MinPlayersPerTeam,
            a.MaxPlayersPerTeam,
            a.GameMastersPerTeam,
            a.Price,
            a.MaxSignups,
            a.MinAge,
            a.CanSignUp,
            a.IsHidden,
            a.IsRoomExclusive,
            a.IsTimeExclusive,
            a.IsReplayable,
            a.PlayerLanguage,
            a.GameMasterLanguage,
            mayManageTeams ? a.KarmaType : null,
            a.AutoSignupCategory,
            a.WordPressId,
            a.UpdatedAt,
            a.ContentWarningsDanish,
            a.ContentWarningsEnglish,
            MaxAge: a.MaxAge,
            JuniorSharedSignupPerDay: a.JuniorSharedSignupPerDay
        );
}
