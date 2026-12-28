using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Workflows.Programme;

using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Coordination;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.HeroForce;

internal sealed class HeroProgrammeFacts(FastasysDbContext db, ProgrammeConflicts conflicts, IActivityBusyPeriods busyPeriods, IParticipantEligibility participants, HeroShiftAttendance attendance) : IHeroProgrammeFacts
{
    // Called inside the writing operation's programme transaction.
    public async Task<bool> HasOverlapAsync(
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
    public Task<IDbContextTransaction?> BeginAsync(CancellationToken ct) => ProgrammeWriteLock.AcquireAsync(db, ct);
    public Task<bool> IsActiveAsync(int participantId, CancellationToken ct) => participants.IsActiveAsync(participantId, ct);
    public Task<int> CountActiveAsync(int[] participantIds, CancellationToken ct) => participants.CountActiveAsync(participantIds, ct);
    public Task<int[]> ReadAttendingAsync(DateTime start, CancellationToken ct, int? participantId = null) => attendance.ReadAsync(start, ct, participantId);
}
