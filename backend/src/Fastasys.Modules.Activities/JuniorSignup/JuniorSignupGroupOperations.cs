using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Activities.JuniorSignup;

internal sealed class JuniorSignupGroupOperations(ActivitiesDbContext db) : IJuniorSignupGroupOperations
{
    public async Task<IReadOnlyList<JuniorSignupDayDto>?> ReadAsync(int activityId, JuniorSignupDaySettings settings, CancellationToken ct)
    {
        if (!await db.Activities.AsNoTracking().AnyAsync(activity => activity.Id == activityId && activity.Type == ActivityType.Junior, ct))
            return null;
        var schedules = await Schedules(activityId, ct);
        var groups = await Groups(activityId, ct);
        return schedules.GroupBy(schedule => ConventionTime.ConventionDayFromStoredUtc(schedule.StartsAt, settings.Cutoff))
            .Where(day => settings.Includes(day.Key)).OrderBy(day => day.Key)
            .Select(day =>
            {
                var group = groups.SingleOrDefault(group => group.Day == day.Key);
                var members = day.OrderBy(schedule => schedule.Id).ToArray();
                var grouped = group is not null;
                return new JuniorSignupDayDto(day.Key, group?.Id, members.Select(member => member.Id).ToArray(),
                    group?.MaxPlayerWishes ?? 0, group?.PlayerWishes ?? 0,
                    grouped || CanGroup(members, day.Key, settings.Cutoff),
                    grouped && group!.WishCount == 0 && !members.Any(member => member.HasSeats));
            }).ToArray();
    }

    public async Task<JuniorSignupGroupResult> SaveAsync(int activityId, DateOnly day, JuniorSignupDayDraft draft, JuniorSignupDaySettings settings, CancellationToken ct)
    {
        if (!settings.Includes(day) || draft.MaxPlayerWishes < 0 || draft.ScheduleIds is null || draft.ScheduleIds.Count < 2
            || draft.ScheduleIds.Distinct().Count() != draft.ScheduleIds.Count)
            return new(JuniorSignupGroupStatus.Invalid, "junior_group_invalid");
        var before = await ScheduleIds(activityId, ct);
        await using var transaction = await LockAsync(activityId, before, ct);
        if (!Enumerable.SequenceEqual(before, await ScheduleIds(activityId, ct)))
            return new(JuniorSignupGroupStatus.Conflict, "junior_group_changed");
        var activity = await db.Activities.AsNoTracking().SingleOrDefaultAsync(row => row.Id == activityId, ct);
        if (activity is null || activity.Type != ActivityType.Junior)
            return new(JuniorSignupGroupStatus.NotFound);
        var group = await db.JuniorSignupGroups.Include(row => row.Members)
            .SingleOrDefaultAsync(row => row.ActivityId == activityId && row.ConventionDay == day, ct);
        var members = (await Schedules(activityId, ct)).Where(row =>
            ConventionTime.ConventionDayFromStoredUtc(row.StartsAt, settings.Cutoff) == day).OrderBy(row => row.Id).ToArray();
        if (!members.Select(row => row.Id).SequenceEqual(draft.ScheduleIds.Order()))
            return new(JuniorSignupGroupStatus.Conflict, "junior_group_changed");
        if (group is null)
        {
            if (!CanGroup(members, day, settings.Cutoff))
                return new(JuniorSignupGroupStatus.Conflict, "junior_group_cannot_configure");
            group = new JuniorSignupGroup
            {
                ActivityId = activityId,
                ConventionDay = day,
                MaxPlayerWishes = draft.MaxPlayerWishes,
                Members = members.Select(member => new JuniorSignupGroupMember { ScheduleId = member.Id }).ToArray()
            };
            db.JuniorSignupGroups.Add(group);
        }
        else
        {
            if (!group.Members.Select(row => row.ScheduleId).Order().SequenceEqual(draft.ScheduleIds.Order()))
                return new(JuniorSignupGroupStatus.Conflict, "junior_group_changed");
            var playerWishes = await db.JuniorSignupGroupWishes.CountAsync(row => row.GroupId == group.Id
                && row.Role == RunSeatRole.Player && !row.Participant.IsAnnulled, ct);
            if (draft.MaxPlayerWishes > 0 && draft.MaxPlayerWishes < playerWishes)
                return new(JuniorSignupGroupStatus.Conflict, "junior_group_limit_below_wishes");
            group.MaxPlayerWishes = draft.MaxPlayerWishes;
        }
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(JuniorSignupGroupStatus.Saved);
    }

    public async Task<JuniorSignupGroupResult> RemoveAsync(int activityId, DateOnly day, JuniorSignupDaySettings settings, CancellationToken ct)
    {
        if (!settings.Includes(day)) return new(JuniorSignupGroupStatus.Invalid, "junior_group_invalid");
        var before = await ScheduleIds(activityId, ct);
        await using var transaction = await LockAsync(activityId, before, ct);
        if (!Enumerable.SequenceEqual(before, await ScheduleIds(activityId, ct)))
            return new(JuniorSignupGroupStatus.Conflict, "junior_group_changed");
        var group = await db.JuniorSignupGroups.Include(row => row.Members)
            .SingleOrDefaultAsync(row => row.ActivityId == activityId && row.ConventionDay == day, ct);
        if (group is null) return new(JuniorSignupGroupStatus.NotFound);
        var ids = group.Members.Select(member => member.ScheduleId).ToArray();
        if (await db.JuniorSignupGroupWishes.AnyAsync(row => row.GroupId == group.Id, ct)
            || await db.RunSeats.AnyAsync(seat => ids.Contains(seat.Run.ScheduleId), ct))
            return new(JuniorSignupGroupStatus.Conflict, "junior_group_has_wishes_or_seats");
        db.JuniorSignupGroupMembers.RemoveRange(group.Members);
        db.JuniorSignupGroups.Remove(group);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(JuniorSignupGroupStatus.Saved);
    }

    // Shared lock order with signup and programme writers: occurrences first, then activity, then groups.
    // The activity row prevents a concurrent new occurrence from slipping into the configured day.
    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction?> LockAsync(int activityId, int[] ids, CancellationToken ct)
    {
        var transaction = await PostgresWriteLock.AcquireAsync(db,
            $"SELECT 1 FROM schedule WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE", ct);
        try
        {
            if (db.Database.IsNpgsql())
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM activities WHERE \"Id\" = {activityId} FOR UPDATE", ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM junior_signup_groups WHERE \"ActivityId\" = {activityId} ORDER BY \"Id\" FOR UPDATE", ct);
            }
            return transaction;
        }
        catch
        {
            if (transaction is not null) await transaction.DisposeAsync();
            throw;
        }
    }

    private Task<int[]> ScheduleIds(int activityId, CancellationToken ct) => db.Schedules.AsNoTracking()
        .Where(row => row.ActivityId == activityId).OrderBy(row => row.Id).Select(row => row.Id).ToArrayAsync(ct);

    private Task<List<DaySchedule>> Schedules(int activityId, CancellationToken ct) => db.Schedules.AsNoTracking()
        .Where(row => row.ActivityId == activityId).Select(row => new DaySchedule(row.Id, row.StartTime, row.EndTime,
            row.AdditionalBlocks.Any(), row.Signups.Any(), row.Runs.Any(run => run.Seats.Any()),
            row.CancelledAt == null && (row.Visibility == null || row.Visibility.ShowInSignup),
            db.JuniorSignupGroupMembers.Any(member => member.ScheduleId == row.Id))).ToListAsync(ct);

    private Task<List<DayGroup>> Groups(int activityId, CancellationToken ct) => db.JuniorSignupGroups.AsNoTracking()
        .Where(row => row.ActivityId == activityId).Select(row => new DayGroup(row.Id, row.ConventionDay,
            row.MaxPlayerWishes, row.Wishes.Count(wish => wish.Role == RunSeatRole.Player && !wish.Participant.IsAnnulled),
            row.Wishes.Count)).ToListAsync(ct);

    private static bool CanGroup(DaySchedule[] members, DateOnly day, int cutoff) => members.Length >= 2
        && members.Any(member => member.IsAvailable)
        && members.All(member => !member.HasBlocks && !member.HasWishes && !member.HasSeats && !member.IsGrouped
            && ConventionTime.ConventionDayFromStoredUtc(member.EndsAt.AddTicks(-1), cutoff) == day);

    private sealed record DaySchedule(int Id, DateTime StartsAt, DateTime EndsAt, bool HasBlocks, bool HasWishes, bool HasSeats, bool IsAvailable, bool IsGrouped);
    private sealed record DayGroup(int Id, DateOnly Day, int MaxPlayerWishes, int PlayerWishes, int WishCount);
}
