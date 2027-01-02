namespace Fastasys.ApiService.Modules.Activities.Contracts;

public sealed record JuniorSignupDaySettings(DateOnly? Start, DateOnly? End, int Cutoff)
{
    public bool Includes(DateOnly day) => Start is { } start && End is { } end && day >= start && day <= end && Cutoff is >= 0 and <= 23;
}

public interface IJuniorSignupDaySettings
{
    Task<JuniorSignupDaySettings> ReadAsync(CancellationToken ct);
    Task<IAsyncDisposable?> AcquireWriteLeaseAsync(CancellationToken ct) => Task.FromResult<IAsyncDisposable?>(null);
}

public sealed record JuniorSignupDayDto(DateOnly Day, int? GroupId, IReadOnlyList<int> ScheduleIds,
    int MaxPlayerWishes, int PlayerWishes, bool CanConfigure, bool CanRemove, bool CapacityDerived = false);

public sealed record JuniorSignupDayDraft(IReadOnlyList<int> ScheduleIds, int MaxPlayerWishes);
public sealed record JuniorSignupModeDraft(bool Enabled);
public enum JuniorSignupGroupStatus { Saved, NotFound, Invalid, Conflict }
public sealed record JuniorSignupGroupResult(JuniorSignupGroupStatus Status, string? Code = null);

public interface IJuniorSignupGroupOperations
{
    Task<IReadOnlyList<JuniorSignupDayDto>?> ReadAsync(int activityId, JuniorSignupDaySettings settings, CancellationToken ct);
    Task<JuniorSignupGroupResult> SaveAsync(int activityId, DateOnly day, JuniorSignupDayDraft draft, JuniorSignupDaySettings settings, CancellationToken ct);
    Task<JuniorSignupGroupResult> SetAutomaticAsync(int activityId, bool enabled, JuniorSignupDaySettings settings, CancellationToken ct);
    Task<JuniorSignupGroupResult> RemoveAsync(int activityId, DateOnly day, JuniorSignupDaySettings settings, CancellationToken ct);
}

public sealed class JuniorSignupGroupConflictException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
