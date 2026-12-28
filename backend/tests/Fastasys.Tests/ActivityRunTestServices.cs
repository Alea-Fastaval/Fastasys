using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Modules.Activities.Runs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Actual controller writes share a PostgreSQL owner; fast synthetic lifecycle tests stage removals as before.
internal sealed class ActivityRunTestServices(FastasysDbContext host) : IActivityRunWrites
{
    internal static void Register(IServiceCollection services) => services.AddScoped<IActivityRunWrites, ActivityRunTestServices>();

    private async Task ExecuteAsync(Func<ActivityRunWrites, Task> action)
    {
        await using var owner = new ActivitiesDbContext(new DbContextOptionsBuilder<ActivitiesDbContext>()
            .UseNpgsql(host.Database.GetConnectionString()).Options);
        await action(new ActivityRunWrites(owner));
    }

    private async Task<T> ExecuteAsync<T>(Func<ActivityRunWrites, Task<T>> action)
    {
        await using var owner = new ActivitiesDbContext(new DbContextOptionsBuilder<ActivitiesDbContext>()
            .UseNpgsql(host.Database.GetConnectionString()).Options);
        return await action(new ActivityRunWrites(owner));
    }

    public Task<int> CreateAsync(int scheduleId, int roomId, DbTransaction? transaction, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.CreateAsync(scheduleId, roomId, transaction, ct));
    public Task UpdateRoomAsync(int id, int roomId, DbTransaction? transaction, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.UpdateRoomAsync(id, roomId, transaction, ct));
    public Task DeleteRunAsync(int id, bool removeParticipants, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.DeleteRunAsync(id, removeParticipants, ct));
    public Task ApplySeatsAsync(IReadOnlyCollection<RunSeatRemoval> removed, IReadOnlyCollection<RunSeatRoleChange> changed,
        IReadOnlyCollection<RunSeatDraft> added, DbTransaction? transaction, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.ApplySeatsAsync(removed, changed, added, transaction, ct));
    public Task<bool> RemoveSeatAsync(int runId, int participantId, CancellationToken ct = default)
        => ExecuteAsync(writes => writes.RemoveSeatAsync(runId, participantId, ct));

    public Task RemoveParticipantAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return ExecuteAsync(writes => writes.RemoveParticipantAsync(participantId, transaction, ct));
        host.RunSeats.RemoveRange(host.RunSeats.Where(row => row.ParticipantId == participantId));
        return Task.CompletedTask;
    }

    public Task ClearSeatsAsync(DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return ExecuteAsync(writes => writes.ClearSeatsAsync(transaction, ct));
        host.RunSeats.RemoveRange(host.RunSeats);
        return Task.CompletedTask;
    }
}
