using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Workflows.Programme;

namespace Fastasys.ApiService.Modules.HeroForce;

internal static class HeroShiftConflicts
{
    // Called inside the writing operation's programme transaction.
    public static async Task<bool> HasOverlapAsync(
        ProgrammeConflicts conflicts,
        IActivityBusyPeriods busyPeriods,
        int participantId,
        int shiftId,
        DateTime arrival,
        DateTime end,
        CancellationToken ct)
    {
        var window = new ProgrammeWindow(arrival, end);
        var blockers = await conflicts.FindHeroBlockersAsync([participantId], [window], ct, shiftId);
        var periods = await busyPeriods.ReadActiveAsync(participantId, ct);
        return blockers.Count > 0 || periods.Any(p => window.Overlaps(new(p.Start, p.End)));
    }
}
