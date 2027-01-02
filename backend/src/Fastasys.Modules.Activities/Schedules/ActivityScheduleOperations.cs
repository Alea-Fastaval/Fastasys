using Fastasys.ApiService.Data;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Data.Common;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities.Catalog;

public sealed record ScheduleDraft(DateTime Start, DateTime End, int? RoomId, DateTimeOffset? BriefingStartTime, int? BriefingRoomId, bool? ShowInSignup = null, bool? ShowInProgramme = null, int? ConventionDayCutoff = null, JuniorSignupDaySettings? AutomaticSettings = null, bool? SignupOnly = null);
public sealed class ScheduleVisibilityConflictException : Exception { }
public sealed record ScheduleBlockDraft(DateTime Start, DateTime End, int? RoomId);

public interface IActivityScheduleWrites
{
    Task<int> CreateAsync(int activityId, ScheduleDraft draft, CancellationToken ct = default);
    Task UpdateAsync(int id, ScheduleDraft draft, ScheduleBlockDraft[]? blocks, DbTransaction? transaction, CancellationToken ct = default);
    Task SetCancellationAsync(int id, bool cancelled, DbTransaction? transaction, CancellationToken ct = default);
    Task DeleteAsync(int id, CancellationToken ct = default);
}

internal sealed class ActivityScheduleOperations(ActivitiesDbContext db, IAuditRequest? auditRequest = null) : IActivityScheduleWrites
{
    public async Task<int> CreateAsync(int activityId, ScheduleDraft draft, CancellationToken ct = default)
    {
        await using var transaction = await PostgresWriteLock.AcquireAsync(db, $"SELECT 1 FROM activities WHERE \"Id\" = {activityId} FOR UPDATE", ct);
        var activity = await db.Activities.SingleAsync(a => a.Id == activityId, ct);
        DateOnly? autoDay = null;
        if (activity.JuniorSharedSignupPerDay) autoDay = AutomaticDay(draft, 0);
        else await CheckGroupingAsync(db, activityId, null, draft, null, ct);
        var schedule = new Schedule { ActivityId = activityId };
        Apply(schedule, draft);
        ApplyVisibility(schedule, draft.ShowInSignup ?? true, draft.ShowInProgramme ?? false, draft.SignupOnly);
        activity.UpdatedAt = DateTimeOffset.UtcNow;
        db.Schedules.Add(schedule);
        await db.SaveChangesAsync(ct);
        if (autoDay is { } day)
        {
            await AddAutoMemberAsync(db, schedule, day, ct);
            await db.SaveChangesAsync(ct);
        }
        if (transaction is not null) await transaction.CommitAsync(ct);
        return schedule.Id;
    }

    public async Task UpdateAsync(int id, ScheduleDraft draft, ScheduleBlockDraft[]? blocks, DbTransaction? transaction, CancellationToken ct = default)
    {
        await using var own = transaction is null
            ? await PostgresWriteLock.AcquireAsync(db, $"SELECT 1 FROM schedule WHERE \"Id\" = {id} FOR UPDATE", ct)
            : null;
        await using var shared = await EnlistAsync(transaction, ct);
        var context = shared ?? db;
        var schedule = await context.Schedules.Include(s => s.Activity).Include(s => s.AdditionalBlocks).Include(s => s.Visibility).SingleAsync(s => s.Id == id, ct);
        if (context.Database.IsNpgsql())
            await context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM activities WHERE \"Id\" = {schedule.ActivityId} FOR UPDATE", ct);
        DateOnly? autoDay = null;
        JuniorSignupGroupMember? currentMember = null;
        if (schedule.Activity.JuniorSharedSignupPerDay)
        {
            autoDay = AutomaticDay(draft, blocks?.Length ?? schedule.AdditionalBlocks.Count);
            currentMember = await context.JuniorSignupGroupMembers.Include(member => member.Group).ThenInclude(group => group.Members)
                .SingleOrDefaultAsync(member => member.ScheduleId == schedule.Id, ct);
            var sameDay = currentMember is not null && currentMember.Group.ConventionDay == autoDay;
            if (!sameDay && (currentMember is not null || autoDay is not null) && (currentMember is not null && await context.JuniorSignupGroupWishes.AnyAsync(wish => wish.GroupId == currentMember.GroupId, ct)
                || await context.RunSeats.AnyAsync(seat => seat.Run.ScheduleId == schedule.Id, ct)
                || await context.ScheduleSignups.AnyAsync(wish => wish.ScheduleId == schedule.Id, ct)))
                throw new JuniorSignupGroupConflictException("junior_group_membership_required");
            if (sameDay && (schedule.StartTime != draft.Start || schedule.EndTime != draft.End)
                && await context.RunSeats.AnyAsync(seat => seat.Run.ScheduleId == schedule.Id, ct))
                throw new JuniorSignupGroupConflictException("junior_group_allocated_time");
        }
        else await CheckGroupingAsync(context, schedule.ActivityId, schedule, draft, blocks, ct);
        if (blocks is not null)
        {
            // Retain matching starts to avoid violating the unique index during replacement.
            var previous = schedule.AdditionalBlocks.ToArray();
            foreach (var old in previous)
            {
                var replacement = blocks.FirstOrDefault(b => b.Start == old.StartTime);
                if (replacement is null)
                    context.ScheduleBlocks.Remove(old);
                else
                {
                    old.EndTime = replacement.End;
                    old.RoomId = replacement.RoomId;
                }
            }
            foreach (var block in blocks.Where(b => previous.All(old => old.StartTime != b.Start)))
                schedule.AdditionalBlocks.Add(new ScheduleBlock { StartTime = block.Start, EndTime = block.End, RoomId = block.RoomId });
        }
        Apply(schedule, draft);
        ApplyVisibility(schedule, draft.ShowInSignup, draft.ShowInProgramme, draft.SignupOnly);
        schedule.Activity.UpdatedAt = DateTimeOffset.UtcNow;
        if (schedule.Activity.JuniorSharedSignupPerDay && currentMember?.Group.ConventionDay != autoDay)
        {
            if (currentMember is not null && autoDay is { } destination)
            {
                var previousGroup = currentMember.Group;
                var last = previousGroup.Members.Count == 1;
                currentMember.Group = await FindOrCreateAutoGroupAsync(context, schedule.ActivityId, destination, ct);
                context.ChangeTracker.DetectChanges();
                if (last) context.JuniorSignupGroups.Remove(previousGroup);
            }
            else if (currentMember is not null) RemoveAutoMember(context, currentMember);
            else if (autoDay is { } day) await AddAutoMemberAsync(context, schedule, day, ct);
        }
        await context.SaveChangesAsync(ct);
        if (own is not null) await own.CommitAsync(ct);
    }

    public async Task SetCancellationAsync(int id, bool cancelled, DbTransaction? transaction, CancellationToken ct = default)
    {
        await using var shared = await EnlistAsync(transaction, ct);
        var context = shared ?? db;
        var schedule = await context.Schedules.Include(s => s.Activity).SingleAsync(s => s.Id == id, ct);
        schedule.CancelledAt = cancelled ? DateTimeOffset.UtcNow : null;
        schedule.Activity.UpdatedAt = DateTimeOffset.UtcNow;
        await context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var transaction = await PostgresWriteLock.AcquireAsync(db, $"SELECT 1 FROM schedule WHERE \"Id\" = {id} FOR UPDATE", ct);
        var schedule = await db.Schedules.Include(row => row.Activity).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (schedule is null) return;
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM activities WHERE \"Id\" = {schedule.ActivityId} FOR UPDATE", ct);
        var member = await db.JuniorSignupGroupMembers.Include(row => row.Group).ThenInclude(group => group.Members)
            .SingleOrDefaultAsync(row => row.ScheduleId == id, ct);
        if (member is not null)
        {
            if (!schedule.Activity.JuniorSharedSignupPerDay
                || await db.JuniorSignupGroupWishes.AnyAsync(wish => wish.GroupId == member.GroupId, ct))
                throw new JuniorSignupGroupConflictException("junior_group_membership_required");
            RemoveAutoMember(db, member);
        }
        db.Schedules.Remove(schedule);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
    }

    private static DateOnly? AutomaticDay(ScheduleDraft draft, int blocks)
    {
        var settings = draft.AutomaticSettings;
        if (settings is null || settings.Start is null || settings.End is null || settings.Cutoff is < 0 or > 23)
            throw new JuniorSignupGroupConflictException("junior_group_changed");
        var day = ConventionTime.ConventionDayFromStoredUtc(draft.Start, settings.Cutoff);
        if (!settings.Includes(day)) return null;
        if (blocks != 0 || ConventionTime.ConventionDayFromStoredUtc(draft.End.AddTicks(-1), settings.Cutoff) != day)
            throw new JuniorSignupGroupConflictException("junior_group_membership_required");
        return day;
    }

    private static async Task AddAutoMemberAsync(ActivitiesDbContext context, Schedule schedule, DateOnly day, CancellationToken ct)
    {
        var group = await FindOrCreateAutoGroupAsync(context, schedule.ActivityId, day, ct);
        context.JuniorSignupGroupMembers.Add(new JuniorSignupGroupMember { ScheduleId = schedule.Id, Group = group });
    }

    private static async Task<JuniorSignupGroup> FindOrCreateAutoGroupAsync(ActivitiesDbContext context, int activityId, DateOnly day, CancellationToken ct)
    {
        var group = await context.JuniorSignupGroups.SingleOrDefaultAsync(row => row.ActivityId == activityId && row.ConventionDay == day, ct);
        if (group is null)
        {
            group = new JuniorSignupGroup { ActivityId = activityId, ConventionDay = day };
            context.JuniorSignupGroups.Add(group);
        }
        return group;
    }

    private static void RemoveAutoMember(ActivitiesDbContext context, JuniorSignupGroupMember member)
    {
        var group = member.Group;
        var last = group.Members.Count == 1;
        context.JuniorSignupGroupMembers.Remove(member);
        if (last) context.JuniorSignupGroups.Remove(group);
    }

    private static async Task CheckGroupingAsync(ActivitiesDbContext context, int activityId, Schedule? existing,
        ScheduleDraft draft, ScheduleBlockDraft[]? blocks, CancellationToken ct)
    {
        var groups = await context.JuniorSignupGroups.AsNoTracking().Where(row => row.ActivityId == activityId)
            .Select(row => new { row.ConventionDay, Members = row.Members.Select(member => member.ScheduleId).ToArray() })
            .ToListAsync(ct);
        if (groups.Count == 0) return;
        if (draft.ConventionDayCutoff is not int cutoff || cutoff is < 0 or > 23)
            throw new JuniorSignupGroupConflictException("junior_group_changed");
        var day = ConventionTime.ConventionDayFromStoredUtc(draft.Start, cutoff);
        var current = existing is null ? null : groups.SingleOrDefault(group => group.Members.Contains(existing.Id));
        if (current is null)
        {
            if (groups.Any(group => group.ConventionDay == day))
                throw new JuniorSignupGroupConflictException("junior_group_membership_required");
            return;
        }
        if (current.ConventionDay != day
            || ConventionTime.ConventionDayFromStoredUtc(draft.End.AddTicks(-1), cutoff) != day
            || (blocks?.Length ?? existing!.AdditionalBlocks.Count) != 0)
            throw new JuniorSignupGroupConflictException("junior_group_membership_required");
        if ((existing!.StartTime != draft.Start || existing.EndTime != draft.End)
            && await context.RunSeats.AnyAsync(seat => seat.Run.ScheduleId == existing.Id, ct))
            throw new JuniorSignupGroupConflictException("junior_group_allocated_time");
    }

    private async Task<ActivitiesDbContext?> EnlistAsync(DbTransaction? transaction, CancellationToken ct)
        => transaction is null ? null : await ModuleDbContexts.EnlistPostgresAsync<ActivitiesDbContext>(transaction, options => new(options, auditRequest), ct);

    private static void ApplyVisibility(Schedule schedule, bool? showInSignup, bool? showInProgramme, bool? signupOnly)
    {
        var signup = showInSignup ?? schedule.Visibility?.ShowInSignup ?? true;
        var programme = showInProgramme ?? schedule.Visibility?.ShowInProgramme ?? true;
        var intent = signup && !programme && (signupOnly ?? schedule.Visibility?.SignupOnly ?? false);
        if (signupOnly == true && !intent || intent && schedule.RoomId is not null)
            throw new ScheduleVisibilityConflictException();
        if (schedule.Visibility is null && signup && programme) return;
        schedule.Visibility ??= new ScheduleVisibility { Schedule = schedule };
        schedule.Visibility.ShowInSignup = signup;
        schedule.Visibility.ShowInProgramme = programme;
        schedule.Visibility.SignupOnly = intent;
    }

    private static void Apply(Schedule schedule, ScheduleDraft draft)
    {
        schedule.StartTime = draft.Start;
        schedule.EndTime = draft.End;
        schedule.RoomId = draft.RoomId;
        schedule.BriefingStartTime = draft.BriefingStartTime;
        schedule.BriefingRoomId = draft.BriefingRoomId;
    }
}
