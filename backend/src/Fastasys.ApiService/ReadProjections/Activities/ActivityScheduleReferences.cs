using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Activities;

// The deletion guard reads the Voting-owned FK without adding a Voting-to-Activities-to-Voting dependency.
internal sealed class ActivityScheduleReferences(FastasysDbContext db) : IActivityScheduleReferences
{
    public Task<bool> HasScenarioBallotsAsync(int scheduleId, CancellationToken ct) =>
        db.Set<ScenarioBallotReference>().AnyAsync(ballot => ballot.ScheduleId == scheduleId, ct);
}

internal sealed class ScenarioBallotReference
{
    public int ScheduleId { get; set; }
}
