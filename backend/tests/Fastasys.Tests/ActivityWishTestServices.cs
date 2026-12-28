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

    public Task RemoveParticipantAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return ExecuteAsync(writes => writes.RemoveParticipantAsync(participantId, transaction, ct));
        host.ScheduleSignups.RemoveRange(host.ScheduleSignups.Where(row => row.ParticipantId == participantId));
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
