namespace Fastasys.ApiService.Modules.Activities.Contracts;

public sealed record ActivitySignupOffer(int Id, ActivityType Type, string Title, string TitleEnglish,
    string DescriptionDanish, string DescriptionEnglish, bool CanSignUp, bool IsTimeExclusive, int GameMastersPerTeam,
    int? MinAge, int WordPressId, ActivityLanguage PlayerLanguage, ActivityLanguage GameMasterLanguage,
    int MaxSignups, int MaxPlayersPerTeam, string ContentWarningsDanish, string ContentWarningsEnglish);
public sealed record ActivitySignupBlock(DateTime StartsAt, DateTime EndsAt);
public sealed record ActivitySignupRunFact(int Id, int ActivityId, int? MinAge, int GameMastersPerTeam, int Price,
    int MaxSignups, ActivityType Type, bool CanSignUp, bool IsTimeExclusive, ActivityLanguage GameMasterLanguage,
    int MaxPlayersPerTeam, DateTime StartTime, DateTime EndTime, IReadOnlyList<ActivitySignupBlock> AdditionalBlocks, int Players);
public readonly record struct ReviewedActivityWish(int ScheduleId, RunSeatRole Role);
public sealed record ActivitySignupWish(int ScheduleId, RunSeatRole Role, int Priority);

public interface IActivitySignupFacts
{
    Task<IReadOnlyList<ActivitySignupOffer>> ReadOffersAsync(CancellationToken ct);
    Task<IReadOnlyList<ActivitySignupRunFact>> ReadRunsAsync(int? excludedParticipantId, CancellationToken ct);
    Task LockRunsAsync(IEnumerable<int> scheduleIds, CancellationToken ct);
    void StageReviewedWishes(int participantId, IReadOnlyCollection<ReviewedActivityWish> reviewed,
        IReadOnlySet<int> offeredScheduleIds, IReadOnlyList<ActivitySignupWish> wanted);
}
