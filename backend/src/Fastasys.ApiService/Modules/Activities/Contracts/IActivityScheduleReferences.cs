namespace Fastasys.ApiService.Modules.Activities.Contracts;

public interface IActivityScheduleReferences
{
    Task<bool> HasScenarioBallotsAsync(int scheduleId, CancellationToken ct);
}
