using Fastasys.ApiService.Modules.Activities.Contracts;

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
    string ContentWarningsEnglish,
    bool ProgrammeVisible = false,
    int? ProgrammeYear = null,
    int? MaxAge = null,
    bool JuniorSharedSignupPerDay = false
);

// Shared create/edit fields. Older clients may omit optional teasers.
public abstract record ActivityFieldsDto
{
    public string? Title { get; init; }
    public string? TitleEnglish { get; init; }
    public string? Author { get; init; }
    public ActivityType Type { get; init; }
    public string? DescriptionDanish { get; init; }
    public string? DescriptionEnglish { get; init; }
    public string? TeaserDanish { get; init; }
    public string? TeaserEnglish { get; init; }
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
    private int? maxAge;
    public int? MaxAge
    {
        get => maxAge;
        init
        {
            maxAge = value;
            HasMaxAge = true;
        }
    }
    // Older clients omit the field. An explicitly supplied null/zero may clear the limit.
    internal bool HasMaxAge { get; private set; }
    public bool CanSignUp { get; init; }
    public bool IsHidden { get; init; }
    public bool? ProgrammeVisible { get; init; }
    public int? ProgrammeYear { get; init; }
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
