using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.HeroForce;

internal static class HeroShiftConflicts
{
    // Called inside the writing operation's transaction. The target shift is not a competing assignment.
    public static async Task<bool> HasOverlapAsync(
        FastasysDbContext db,
        IActivityBusyPeriods busyPeriods,
        int participantId,
        int shiftId,
        DateTime start,
        DateTime end,
        CancellationToken ct)
    {
        var overlaps = await db.HeroForceShiftParticipants.AnyAsync(
            a => a.ParticipantId == participantId && a.ShiftId != shiftId
                && a.Shift.StartTime < end && start < a.Shift.EndTime,
            ct
        );
        var periods = await busyPeriods.ReadActivePrimaryAsync(participantId, ct);
        return overlaps || periods.Any(p => p.Start < end && start < p.End);
    }
}
