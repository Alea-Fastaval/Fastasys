using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Authorization;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Workflows.Programme;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities.Catalog;

public record ActivitySummaryDto(
    int Id,
    string Title,
    string TitleEnglish,
    ActivityType Type,
    bool IsHidden,
    int ScheduleCount,
    int UpcomingScheduleCount
);

public record ActivityDto(
    int Id,
    string Title,
    string TitleEnglish,
    string Author,
    ActivityType Type,
    string DescriptionDanish,
    string DescriptionEnglish,
    string TeaserDanish,
    string TeaserEnglish,
    string Note,
    decimal DurationHours,
    int MinPlayersPerTeam,
    int MaxPlayersPerTeam,
    int GameMastersPerTeam,
    int Price,
    int MaxSignups,
    int? MinAge,
    bool CanSignUp,
    bool IsHidden,
    bool IsRoomExclusive,
    bool IsTimeExclusive,
    bool IsReplayable,
    ActivityLanguage PlayerLanguage,
    ActivityLanguage GameMasterLanguage,
    KarmaType? KarmaType,
    AutoSignupCategory AutoSignupCategory,
    int WordPressId,
    DateTimeOffset UpdatedAt,
    string ContentWarningsDanish,
    string ContentWarningsEnglish
);

// The fields of the previous system create and edit forms, which are the same. Teasers are not part of them.
public abstract record ActivityFieldsDto
{
    public string? Title { get; init; }
    public string? TitleEnglish { get; init; }
    public string? Author { get; init; }
    public ActivityType Type { get; init; }
    public string? DescriptionDanish { get; init; }
    public string? DescriptionEnglish { get; init; }
    public string? ContentWarningsDanish { get; init; }
    public string? ContentWarningsEnglish { get; init; }
    public string? Note { get; init; }
    public decimal DurationHours { get; init; }
    public int MinPlayersPerTeam { get; init; }
    public int MaxPlayersPerTeam { get; init; }
    public int GameMastersPerTeam { get; init; }
    public int Price { get; init; }
    public int MaxSignups { get; init; }
    public int? MinAge { get; init; }
    public bool CanSignUp { get; init; }
    public bool IsHidden { get; init; }
    public bool IsRoomExclusive { get; init; }
    public bool IsTimeExclusive { get; init; }
    public bool IsReplayable { get; init; }
    public ActivityLanguage PlayerLanguage { get; init; }
    public ActivityLanguage GameMasterLanguage { get; init; }
    public KarmaType? KarmaType { get; init; }
    public AutoSignupCategory AutoSignupCategory { get; init; }
    public int WordPressId { get; init; }
}

public record CreateActivityDto : ActivityFieldsDto;

public record UpdateActivityDto : ActivityFieldsDto;

public record UpdateActivityKarmaDto(KarmaType? KarmaType);

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "ActivityView")]
[AuditChanges]
public partial class ActivitiesController(FastasysDbContext db, ILogger<ActivitiesController> logger, KarmaService karma, IRoomBookingFacts roomFacts, IActivityScheduleReferences references, ProgrammeConflicts programmeConflicts)
    : ControllerBase
{
    public const int MaxTextLength = 256;
    public const int HighestAllowedAge = 200;
    public const int MaxSignupsLimit = 1000;
    private readonly KarmaService _karma = karma;
    private bool MayManageTeams => TeamPlacementAccess.CanManage(ControllerContext.HttpContext?.User);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<ActivitySummaryDto>>> GetAll()
    {
        var now = DateTime.UtcNow;
        var activities = await db
            .Activities.AsNoTracking()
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

        return Ok(sorted);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ActivityDto>> Get(int id)
    {
        var activity = await db.Activities.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (activity == null)
            return NotFound(new { message = "Activity not found" });
        return Ok(ToDto(activity));
    }

    [HttpPost]
    [Authorize(Policy = "ActivityManagement")]
    public async Task<ActionResult<ActivityDto>> Create([FromBody] CreateActivityDto dto)
    {
        var (isValid, error) = Validate(dto);
        if (!isValid)
            return BadRequest(new { message = error });

        var activity = new Activity();
        Apply(activity, dto);

        db.Activities.Add(activity);
        await db.SaveChangesAsync();

        logger.LogInformation("Activity {ActivityId} created by user {UserId}", activity.Id, CurrentUserId());

        return CreatedAtAction(nameof(Get), new { id = activity.Id }, ToDto(activity));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "ActivityManagement")]
    public async Task<ActionResult<ActivityDto>> Update(int id, [FromBody] UpdateActivityDto dto)
    {
        var activity = await db.Activities.FindAsync(id);
        if (activity == null)
            return NotFound(new { message = "Activity not found" });

        var (isValid, error) = Validate(dto);
        if (!isValid)
            return BadRequest(new { message = error });

        Apply(activity, dto);
        await db.SaveChangesAsync();

        logger.LogInformation("Activity {ActivityId} updated by user {UserId}", activity.Id, CurrentUserId());

        return Ok(ToDto(activity));
    }

    [HttpPatch("{id:int}/karma")]
    [Authorize(Policy = TeamPlacementAccess.Policy)]
    public async Task<ActionResult<UpdateActivityKarmaDto>> UpdateKarma(int id, UpdateActivityKarmaDto dto)
    {
        if (dto.KarmaType is not { } karmaType || !Enum.IsDefined(karmaType))
            return BadRequest(new { message = "Unknown karma type" });

        var activity = await db.Activities.FindAsync(id);
        if (activity is null)
            return NotFound(new { message = "Activity not found" });

        if (activity.KarmaType != karmaType)
        {
            activity.KarmaType = karmaType;
            activity.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            logger.LogInformation("Activity {ActivityId} karma updated by user {UserId}", id, CurrentUserId());
        }

        return Ok(new UpdateActivityKarmaDto(activity.KarmaType));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "ActivityManagement")]
    public async Task<IActionResult> Delete(int id)
    {
        var activity = await db.Activities.FindAsync(id);
        if (activity == null)
            return NotFound(new { message = "Activity not found" });

        if (await db.Schedules.AnyAsync(s => s.ActivityId == id))
        {
            return Conflict(new { message = "Activity has schedules and cannot be deleted" });
        }

        db.Activities.Remove(activity);
        await db.SaveChangesAsync();

        logger.LogInformation("Activity {ActivityId} deleted by user {UserId}", id, CurrentUserId());

        return Ok(new { message = "Activity deleted successfully" });
    }

    // The previous system only validates in the browser (number inputs with min/max); the same limits are enforced here.
    // Returns whether the input is valid and, if not, why. Invalid input is expected, so it never throws.
    private static (bool IsValid, string Error) Validate(ActivityFieldsDto dto)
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
        if (dto.MaxSignups is < 0 or > MaxSignupsLimit)
            return (false, $"Max signups must be between 0 and {MaxSignupsLimit}");

        return (true, string.Empty);
    }

    private void Apply(Activity activity, ActivityFieldsDto dto)
    {
        activity.Title = dto.Title ?? string.Empty;
        activity.TitleEnglish = dto.TitleEnglish ?? string.Empty;
        activity.Author = dto.Author ?? string.Empty;
        activity.Type = dto.Type;
        activity.DescriptionDanish = dto.DescriptionDanish ?? string.Empty;
        activity.DescriptionEnglish = dto.DescriptionEnglish ?? string.Empty;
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
        activity.CanSignUp = dto.CanSignUp;
        activity.IsHidden = dto.IsHidden;
        activity.IsRoomExclusive = dto.IsRoomExclusive;
        activity.IsTimeExclusive = dto.IsTimeExclusive;
        activity.IsReplayable = dto.IsReplayable;
        activity.PlayerLanguage = dto.PlayerLanguage;
        activity.GameMasterLanguage = dto.GameMasterLanguage;
        // Older activity forms always sent this field; do not overwrite existing karma on an ordinary edit.
        if (MayManageTeams && dto.KarmaType is { } karmaType)
            activity.KarmaType = karmaType;
        activity.AutoSignupCategory = dto.AutoSignupCategory;
        activity.WordPressId = dto.WordPressId;
        activity.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static string NormalizeContentWarnings(string warnings) =>
        string.Join('\n', warnings.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    // The previous system removes the age requirement when the posted age is empty(), which includes 0
    private static int? NormalizeAge(int? age) => age is null or 0 ? null : age;

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);

    private ActivityDto ToDto(Activity a) =>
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
            MayManageTeams ? a.KarmaType : null,
            a.AutoSignupCategory,
            a.WordPressId,
            a.UpdatedAt,
            a.ContentWarningsDanish,
            a.ContentWarningsEnglish
        );
}
