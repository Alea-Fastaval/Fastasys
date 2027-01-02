using Fastasys.ApiService.Modules.Activities.Contracts;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Activities.Persistence;

/// <summary>
/// An activity (the previous system: aktiviteter) is the abstraction over scenarios, board games and other events.
/// A concrete run of it is a <see cref="Schedule"/>.
/// </summary>
[Table("activities")]
internal class Activity
{
    public int Id { get; set; }

    [MaxLength(256)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(256)]
    public string TitleEnglish { get; set; } = string.Empty;

    [MaxLength(256)]
    public string Author { get; set; } = string.Empty;

    public ActivityType Type { get; set; } = ActivityType.BoardGame;

    // The previous system: foromtale / description_en
    public string DescriptionDanish { get; set; } = string.Empty;
    public string DescriptionEnglish { get; set; } = string.Empty;

    // Public-facing, plain-text warnings, kept separate from organizers' internal notes.
    public const int ContentWarningsLimit = 1500;

    [MaxLength(ContentWarningsLimit)]
    public string ContentWarningsDanish { get; set; } = string.Empty;

    [MaxLength(ContentWarningsLimit)]
    public string ContentWarningsEnglish { get; set; } = string.Empty;

    // The previous system: teaser_dk / teaser_en. Public-facing short descriptions.
    public string TeaserDanish { get; set; } = string.Empty;
    public string TeaserEnglish { get; set; } = string.Empty;

    // Admin-only note
    public string Note { get; set; } = string.Empty;

    [Precision(5, 2)]
    public decimal DurationHours { get; set; }

    public int MinPlayersPerTeam { get; set; }
    public int MaxPlayersPerTeam { get; set; }
    public int GameMastersPerTeam { get; set; }

    // Whole DKK, like the previous system
    public int Price { get; set; }

    // 0 means no limit
    public int MaxSignups { get; set; }

    // Inclusive age limits at convention start; null means no requirement.
    public int? MinAge { get; set; }
    public int? MaxAge { get; set; }
    public bool JuniorSharedSignupPerDay { get; set; }

    public bool CanSignUp { get; set; } = true;
    public bool IsHidden { get; set; }
    public bool IsRoomExclusive { get; set; } = true;
    public bool IsTimeExclusive { get; set; } = true;
    public bool IsReplayable { get; set; }

    public ActivityLanguage PlayerLanguage { get; set; } = ActivityLanguage.Danish;
    public ActivityLanguage GameMasterLanguage { get; set; } = ActivityLanguage.Danish;

    public KarmaType KarmaType { get; set; } = KarmaType.None;
    public AutoSignupCategory AutoSignupCategory { get; set; } = AutoSignupCategory.None;

    // WordPress post id on fastaval.dk, 0 means none
    public int WordPressId { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public virtual ICollection<Schedule> Schedules { get; set; } = new List<Schedule>();
}





/// <summary>
/// A schedule (the previous system: afvikling) is one occurrence of an activity. Its room is the meeting room;
/// the teams playing it are its runs, each in its own room.
/// </summary>
[Table("schedule")]
internal class Schedule
{
    public int Id { get; set; }
    public int ActivityId { get; set; }
    public virtual Activity Activity { get; set; } = null!;
    public ScheduleVisibility? Visibility { get; set; }

    // Stored in UTC
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }

    // When the schedule was cancelled; null means it isn't. This is the only cancellation state (no separate flag to
    // keep in sync), so queries filter on CancelledAt == null / != null.
    public DateTimeOffset? CancelledAt { get; set; }

    // Meeting room; null means none (the previous system shows "Mødested: spørg venligst i informationen.")
    public int? RoomId { get; set; }
    public virtual ActivityRoomReference? Room { get; set; }

    // Staff schedule data; this is neither the common meeting point nor an allocated team room.
    public DateTimeOffset? BriefingStartTime { get; set; }
    public int? BriefingRoomId { get; set; }
    public virtual ActivityRoomReference? BriefingRoom { get; set; }

    public virtual ICollection<ScheduleBlock> AdditionalBlocks { get; set; } = new List<ScheduleBlock>();
    public ICollection<ScheduleSignup> Signups { get; set; } = new List<ScheduleSignup>();
    public ICollection<Run> Runs { get; set; } = new List<Run>();

}

/// <summary>A continuation of the same occurrence. With no override, each team retains its own room.</summary>
[Table("schedule_blocks")]
internal class ScheduleBlock
{
    public int Id { get; set; }
    public int ScheduleId { get; set; }
    public Schedule Schedule { get; set; } = null!;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public int? RoomId { get; set; }
    public ActivityRoomReference? Room { get; set; }
}

internal sealed class ActivityRoomReference { public int Id { get; set; } }
