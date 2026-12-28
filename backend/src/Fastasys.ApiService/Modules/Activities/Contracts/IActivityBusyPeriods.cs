namespace Fastasys.ApiService.Modules.Activities.Contracts;

public readonly record struct ActivityBusyPeriod(DateTime Start, DateTime End);

public interface IActivityBusyPeriods
{
    // Actual active assignments, including additional play blocks; signup wishes do not count.
    Task<IReadOnlyList<ActivityBusyPeriod>> ReadActiveAsync(int participantId, CancellationToken ct);
}
