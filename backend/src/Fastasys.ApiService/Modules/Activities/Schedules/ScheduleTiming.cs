using Fastasys.ApiService.Modules.Activities.Domain;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities.Schedules;

internal static class ScheduleTiming
{
    internal static IEnumerable<(DateTime Start, DateTime End)> Windows(Schedule schedule) =>
        schedule.AdditionalBlocks.Select(block => (block.StartTime, block.EndTime))
            .Prepend((schedule.StartTime, schedule.EndTime));

    // An override is a common room for the occurrence's continuation; otherwise the assigned team room carries over.
    internal static IEnumerable<RoomBooking> Bookings(int roomId, DateTime start, DateTime end,
        bool exclusive, IEnumerable<ScheduleBlock> blocks) =>
        blocks.Select(block => new RoomBooking(block.RoomId ?? roomId, block.StartTime, block.EndTime, exclusive))
            .Prepend(new RoomBooking(roomId, start, end, exclusive));

    internal static bool AreRoomsFree(IEnumerable<RoomBooking> requested, IReadOnlyCollection<RoomBooking> existing) =>
        requested.All(booking => !RunRules.IsRoomOccupied(booking.RoomId, booking.Start, booking.End,
            booking.IsRoomExclusive, existing));

    internal static async Task<List<RoomBooking>> LoadRoomBookingsAsync(FastasysDbContext db,
        int? excludingRunId = null, int? excludingScheduleId = null)
    {
        var runs = db.Runs.AsNoTracking().Where(run => run.Schedule.CancelledAt == null
            && (!excludingRunId.HasValue || run.Id != excludingRunId)
            && (!excludingScheduleId.HasValue || run.ScheduleId != excludingScheduleId));
        var existing = await runs
            .Select(run => new RoomBooking(run.RoomId, run.Schedule.StartTime, run.Schedule.EndTime,
                run.Schedule.Activity.IsRoomExclusive))
            .ToListAsync();

        var extra = await (
            from run in runs
            join block in db.ScheduleBlocks on run.ScheduleId equals block.ScheduleId
            select new RoomBooking(block.RoomId ?? run.RoomId, block.StartTime, block.EndTime,
                run.Schedule.Activity.IsRoomExclusive)
        ).ToListAsync();
        existing.AddRange(extra.Distinct());
        return existing;
    }
}
