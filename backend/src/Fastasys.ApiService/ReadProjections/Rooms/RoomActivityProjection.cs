using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.ReadProjections.Rooms;

// Deliberate cross-module projection, wired at the composition root. The room
// delete guard reads both activity and lodging references inside the same scoped
// context and transaction; ownership of either allocation does not move here.
internal sealed class RoomActivityProjection(FastasysDbContext db, IOptions<ConventionOptions> convention) : IRoomActivityProjection
{
    public async Task<IReadOnlyList<RoomActivityDto>> ReadAsync(int id, CancellationToken ct)
    {
        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        if (year is not (> 1 and < 9999))
            return Array.Empty<RoomActivityDto>();

        // The convention year is Danish local time; schedules are stored as UTC instants.
        var startOfYear = SignupOpeningRules.CopenhagenToUtc(new DateTime(year.Value, 1, 1));
        var endOfYear = SignupOpeningRules.CopenhagenToUtc(new DateTime(year.Value + 1, 1, 1));

        var runs = db.Runs.AsNoTracking().Where(run =>
            run.Schedule.CancelledAt == null && !run.Schedule.Activity.IsHidden);
        var activities = await runs
            .Where(run => run.RoomId == id
                && run.Schedule.StartTime >= startOfYear
                && run.Schedule.StartTime < endOfYear
                && run.Schedule.EndTime > run.Schedule.StartTime)
            .Select(run => new RoomActivityDto(
                run.Id, run.Schedule.ActivityId, run.Schedule.Activity.Title, run.Schedule.StartTime, run.Schedule.EndTime, run.Number))
            .ToListAsync(ct);
        var extra = await (
            from run in runs
            join block in db.ScheduleBlocks on run.ScheduleId equals block.ScheduleId
            where (block.RoomId ?? run.RoomId) == id && block.StartTime >= startOfYear && block.StartTime < endOfYear
                && (!block.RoomId.HasValue || !run.Schedule.Runs.Any(other => other.Id < run.Id))
            select new RoomActivityDto(run.Id, run.Schedule.ActivityId, run.Schedule.Activity.Title,
                block.StartTime, block.EndTime, block.RoomId.HasValue ? null : run.Number)
        ).ToListAsync(ct);
        return activities.Concat(extra).OrderBy(row => row.Start).ThenBy(row => row.End)
            .ThenBy(row => row.TeamNumber).ThenBy(row => row.Id).ToList();
    }

    public async Task<bool> IsReferencedAsync(int id, CancellationToken ct) =>
        await db.Runs.AnyAsync(run => run.RoomId == id, ct) ||
        await db.Schedules.AnyAsync(schedule => schedule.RoomId == id, ct) ||
        await db.ScheduleBlocks.AnyAsync(block => block.RoomId == id, ct) ||
        await db.LodgingAssignments.AnyAsync(assignment => assignment.RoomId == id, ct);
}
