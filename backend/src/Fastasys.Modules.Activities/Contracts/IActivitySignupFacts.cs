namespace Fastasys.ApiService.Modules.Activities.Contracts;

public sealed record ActivitySignupOffer(int Id, ActivityType Type, string Title, string TitleEnglish,
    string DescriptionDanish, string DescriptionEnglish, bool CanSignUp, bool IsTimeExclusive, int GameMastersPerTeam,
    int? MinAge, int WordPressId, ActivityLanguage PlayerLanguage, ActivityLanguage GameMasterLanguage,
    int MaxSignups, int MaxPlayersPerTeam, string ContentWarningsDanish, string ContentWarningsEnglish, int? MaxAge = null);
public readonly record struct ScheduleWindow(DateTime StartsAt, DateTime EndsAt);
public sealed record ActivitySignupRunFact(int Id, int ActivityId, int? MinAge, int GameMastersPerTeam, int Price,
    int MaxSignups, ActivityType Type, bool CanSignUp, bool IsTimeExclusive, ActivityLanguage GameMasterLanguage,
    int MaxPlayersPerTeam, DateTime StartTime, DateTime EndTime, IReadOnlyList<ScheduleWindow> AdditionalBlocks, int Players,
    int? JuniorSignupGroupId = null, int? MaxAge = null, int TeamCount = 0);
public sealed record ActivitySignupGroupFact(int Id, int ActivityId, DateOnly ConventionDay, int MaxPlayerWishes,
    int PlayerWishes, IReadOnlyList<int> MemberScheduleIds, bool OwnAssigned = false, bool CapacityDerived = false);
public readonly record struct ReviewedJuniorGroupWish(int GroupId, RunSeatRole Role);
public sealed record JuniorGroupWish(int GroupId, RunSeatRole Role, int Priority);
public readonly record struct ReviewedActivityWish(int ScheduleId, RunSeatRole Role);
public sealed record ActivitySignupWish(int ScheduleId, RunSeatRole Role, int Priority);

public sealed record ActivitySignupRevisionFacts(bool HasAllocatedSeat, IReadOnlyList<int> WishScheduleIds);

public interface IActivitySignupFacts
{
    Task<IReadOnlyList<ActivitySignupOffer>> ReadOffersAsync(CancellationToken ct);
    Task<IReadOnlyList<ActivitySignupRunFact>> ReadRunsAsync(int? excludedParticipantId, CancellationToken ct);
    Task<IReadOnlyList<ActivitySignupGroupFact>> ReadJuniorSignupGroupsAsync(int? excludedParticipantId, CancellationToken ct);
    Task<ActivitySignupRevisionFacts> ReadParticipantRevisionFactsAsync(int participantId, CancellationToken ct);
    Task LockRunsAsync(IEnumerable<int> scheduleIds, CancellationToken ct);
    Task<bool> LockSignupChoicesAsync(IEnumerable<int> scheduleIds, IEnumerable<int> groupIds, CancellationToken ct);
}
