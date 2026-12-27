namespace Fastasys.ApiService.Modules.Activities.Contracts;

public readonly record struct ActivityBusyPeriod(DateTime Start, DateTime End);

public interface IActivityBusyPeriods
{
    // Preserve the existing Hero Force conflict semantics until the shared scheduling
    // policy in issue #306 is implemented: active, exclusive, primary intervals only.
    Task<IReadOnlyList<ActivityBusyPeriod>> ReadActivePrimaryAsync(int participantId, CancellationToken ct);
}
