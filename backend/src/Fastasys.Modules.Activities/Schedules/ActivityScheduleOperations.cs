using Fastasys.ApiService.Data;
using System.Data.Common;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities.Catalog;

public sealed record ScheduleDraft(DateTime Start, DateTime End, int? RoomId, DateTimeOffset? BriefingStartTime, int? BriefingRoomId, bool? ShowInSignup = null, bool? ShowInProgramme = null);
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
        var activity = await db.Activities.SingleAsync(a => a.Id == activityId, ct);
        var schedule = new Schedule { ActivityId = activityId };
        Apply(schedule, draft);
        ApplyVisibility(schedule, draft.ShowInSignup ?? true, draft.ShowInProgramme ?? false);
        activity.UpdatedAt = DateTimeOffset.UtcNow;
        db.Schedules.Add(schedule);
        await db.SaveChangesAsync(ct);
        return schedule.Id;
    }

    public async Task UpdateAsync(int id, ScheduleDraft draft, ScheduleBlockDraft[]? blocks, DbTransaction? transaction, CancellationToken ct = default)
    {
        await using var shared = await EnlistAsync(transaction, ct);
        var context = shared ?? db;
        var schedule = await context.Schedules.Include(s => s.Activity).Include(s => s.AdditionalBlocks).Include(s => s.Visibility).SingleAsync(s => s.Id == id, ct);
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
        ApplyVisibility(schedule, draft.ShowInSignup, draft.ShowInProgramme);
        schedule.Activity.UpdatedAt = DateTimeOffset.UtcNow;
        await context.SaveChangesAsync(ct);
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
        var schedule = await db.Schedules.SingleOrDefaultAsync(s => s.Id == id, ct);
        if (schedule is null) return;
        db.Schedules.Remove(schedule);
        await db.SaveChangesAsync(ct);
    }

    private async Task<ActivitiesDbContext?> EnlistAsync(DbTransaction? transaction, CancellationToken ct)
        => transaction is null ? null : await ModuleDbContexts.EnlistPostgresAsync<ActivitiesDbContext>(transaction, options => new(options, auditRequest), ct);

    private static void ApplyVisibility(Schedule schedule, bool? showInSignup, bool? showInProgramme)
    {
        var signup = showInSignup ?? schedule.Visibility?.ShowInSignup ?? true;
        var programme = showInProgramme ?? schedule.Visibility?.ShowInProgramme ?? true;
        if (schedule.Visibility is null && signup && programme) return;
        schedule.Visibility ??= new ScheduleVisibility { Schedule = schedule };
        schedule.Visibility.ShowInSignup = signup;
        schedule.Visibility.ShowInProgramme = programme;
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
