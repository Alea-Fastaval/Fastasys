using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Wishes;
using ActivitiesDbContext = Fastasys.Modules.Activities.Persistence.ActivitiesDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Existing fast signup fixtures stage reviewed wishes in their synthetic host unit of work;
// real PostgreSQL controllers and ownership tests execute the actual module.
internal sealed class ActivityWishTestServices(FastasysDbContext host) : IActivityWishWrites
{
    internal static void Register(IServiceCollection services) => services.AddScoped<IActivityWishWrites, ActivityWishTestServices>();

    private async Task ExecuteAsync(Func<ActivityWishWrites, Task> action)
    {
        await using var owner = new ActivitiesDbContext(new DbContextOptionsBuilder<ActivitiesDbContext>()
            .UseNpgsql(host.Database.GetConnectionString()).Options);
        await action(new ActivityWishWrites(owner));
    }

    public Task ReplaceReviewedAsync(int participantId, IReadOnlyCollection<ReviewedActivityWish> reviewed,
        IReadOnlySet<int> offeredScheduleIds, IReadOnlyList<ActivitySignupWish> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return ExecuteAsync(writes => writes.ReplaceReviewedAsync(participantId, reviewed, offeredScheduleIds, wanted, transaction, ct));
        var rows = host.ScheduleSignups.Local.Where(row => row.ParticipantId == participantId).ToArray();
        var plan = ReviewedWishChanges.Plan(rows.Select(row => new ReviewedActivityWish(row.ScheduleId, row.Role)), reviewed, offeredScheduleIds, wanted);
        host.ScheduleSignups.RemoveRange(rows.Where(row => plan.Remove.Contains(new(row.ScheduleId, row.Role))));
        foreach (var choice in plan.Change) rows.Single(row => row.ScheduleId == choice.ScheduleId && row.Role == choice.Role).Priority = choice.Priority;
        foreach (var choice in plan.Add) host.ScheduleSignups.Add(new ScheduleSignup { ParticipantId = participantId, ScheduleId = choice.ScheduleId, Role = choice.Role, Priority = choice.Priority });
        return Task.CompletedTask;
    }

    public Task ReplaceReviewedGroupsAsync(int participantId, IReadOnlyCollection<ReviewedJuniorGroupWish> reviewed,
        IReadOnlySet<int> offeredGroupIds, IReadOnlyList<JuniorGroupWish> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return ExecuteAsync(writes => writes.ReplaceReviewedGroupsAsync(participantId, reviewed, offeredGroupIds, wanted, transaction, ct));
        if (reviewed.Count == 0 && wanted.Count == 0) return Task.CompletedTask;
        var rows = host.JuniorSignupGroupWishes.Local.Where(row => row.ParticipantId == participantId).ToArray();
        var plan = ReviewedGroupWishChanges.Plan(rows.Select(row => new ReviewedJuniorGroupWish(row.GroupId, row.Role)), reviewed, offeredGroupIds, wanted);
        var roleChangedGroups = plan.Remove.Select(wish => wish.GroupId).Concat(plan.Add.Select(wish => wish.GroupId)).Distinct().ToArray();
        if (roleChangedGroups.Length > 0 && host.RunSeats.Any(seat => seat.ParticipantId == participantId
            && seat.Run.Schedule.CancelledAt == null && host.JuniorSignupGroupMembers.Any(member =>
                member.ScheduleId == seat.Run.ScheduleId && roleChangedGroups.Contains(member.GroupId))))
            throw new DbUpdateConcurrencyException("A Junior group wish already has an allocated seat.");
        host.JuniorSignupGroupWishes.RemoveRange(rows.Where(row => plan.Remove.Contains(new(row.GroupId, row.Role))));
        foreach (var choice in plan.Change) rows.Single(row => row.GroupId == choice.GroupId && row.Role == choice.Role).Priority = choice.Priority;
        foreach (var choice in plan.Add) host.JuniorSignupGroupWishes.Add(new JuniorSignupGroupWish
        {
            ParticipantId = participantId,
            GroupId = choice.GroupId,
            Role = choice.Role,
            Priority = choice.Priority
        });
        return Task.CompletedTask;
    }

    public Task RemoveParticipantAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return ExecuteAsync(writes => writes.RemoveParticipantAsync(participantId, transaction, ct));
        host.ScheduleSignups.RemoveRange(host.ScheduleSignups.Where(row => row.ParticipantId == participantId));
        host.JuniorSignupGroupWishes.RemoveRange(host.JuniorSignupGroupWishes.Where(row => row.ParticipantId == participantId));
        return Task.CompletedTask;
    }

    public Task ReplaceAsync(int participantId, IReadOnlyCollection<ReviewedActivityWish> reviewed, IReadOnlyList<ActivitySignupWish> choices, DbTransaction? transaction, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.ReplaceAsync(participantId, reviewed, choices, transaction, ct));
    public Task UpdateAsync(int participantId, ReviewedActivityWish source, ActivitySignupWish target, DbTransaction? transaction, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.UpdateAsync(participantId, source, target, transaction, ct));
    public Task UpdatePrioritiesAsync(int participantId, IReadOnlyList<ActivitySignupWish> choices, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.UpdatePrioritiesAsync(participantId, choices, ct));
    public Task DeleteAsync(int participantId, ReviewedActivityWish key, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.DeleteAsync(participantId, key, ct));
}
