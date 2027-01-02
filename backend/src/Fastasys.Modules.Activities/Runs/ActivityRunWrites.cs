using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Activities.Domain;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Activities.Runs;

internal sealed class ActivityRunWrites(ActivitiesDbContext db, IAuditRequest? auditRequest = null) : IActivityRunWrites
{
    public async Task<int> CreateAsync(int scheduleId, int roomId, DbTransaction? transaction, CancellationToken ct = default)
    {
        await using var shared = await EnlistAsync(transaction, ct);
        var owner = shared ?? db;
        var numbers = await owner.Runs.Where(r => r.ScheduleId == scheduleId).Select(r => r.Number).ToListAsync(ct);
        var run = new Run { ScheduleId = scheduleId, RoomId = roomId, Number = RunRules.NextRunNumber(numbers) };
        owner.Runs.Add(run);
        await owner.SaveChangesAsync(ct);
        return run.Id;
    }

    public async Task UpdateRoomAsync(int id, int roomId, DbTransaction? transaction, CancellationToken ct = default)
    {
        await using var shared = await EnlistAsync(transaction, ct);
        var owner = shared ?? db;
        var run = await owner.Runs.SingleAsync(r => r.Id == id, ct);
        run.RoomId = roomId;
        await owner.SaveChangesAsync(ct);
    }

    public async Task DeleteRunAsync(int id, bool removeParticipants, CancellationToken ct = default)
    {
        var scheduleId = await db.Runs.Where(row => row.Id == id).Select(row => (int?)row.ScheduleId).SingleOrDefaultAsync(ct);
        if (scheduleId is null) return;
        await using var transaction = await PostgresWriteLock.AcquireAsync(db,
            $"SELECT 1 FROM schedule WHERE \"Id\" = {scheduleId.Value} FOR UPDATE", ct);
        var run = await db.Runs.Include(r => r.Seats).SingleOrDefaultAsync(r => r.Id == id, ct);
        if (run is null) return;
        if (removeParticipants) db.RunSeats.RemoveRange(run.Seats);
        db.Runs.Remove(run);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
    }

    public async Task ApplySeatsAsync(IReadOnlyCollection<RunSeatRemoval> removed, IReadOnlyCollection<RunSeatRoleChange> changed,
        IReadOnlyCollection<RunSeatDraft> added, DbTransaction? transaction, CancellationToken ct = default)
    {
        await using var shared = await EnlistAsync(transaction, ct);
        var owner = shared ?? db;
        var runIds = removed.Select(row => row.RunId).Concat(changed.Select(row => row.RunId)).Distinct().ToArray();
        var participantIds = removed.Select(row => row.ParticipantId).Concat(changed.Select(row => row.ParticipantId)).Distinct().ToArray();
        var seats = runIds.Length == 0 ? [] : await owner.RunSeats
            .Where(row => runIds.Contains(row.RunId) && participantIds.Contains(row.ParticipantId)).ToListAsync(ct);
        var byKey = seats.ToDictionary(row => (row.RunId, row.SeatNumber, row.ParticipantId));
        RunSeat Seat(int runId, int seatNumber, int participantId) =>
            byKey.GetValueOrDefault((runId, seatNumber, participantId))
                ?? throw new DbUpdateConcurrencyException("A participant's seat changed");
        foreach (var removal in removed) owner.RunSeats.Remove(Seat(removal.RunId, removal.SeatNumber, removal.ParticipantId));
        foreach (var change in changed) Seat(change.RunId, change.SeatNumber, change.ParticipantId).Role = change.Role;
        foreach (var add in added)
            owner.RunSeats.Add(new RunSeat { RunId = add.RunId, SeatNumber = add.SeatNumber, ParticipantId = add.ParticipantId, Role = add.Role });
        await owner.SaveChangesAsync(ct);
    }

    public async Task<bool> RemoveSeatAsync(int runId, int participantId, CancellationToken ct = default)
    {
        var seat = await db.RunSeats.SingleOrDefaultAsync(row => row.RunId == runId && row.ParticipantId == participantId, ct);
        if (seat is null) return false;
        db.RunSeats.Remove(seat);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task RemoveParticipantAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Run-seat removal requires the shared participant deletion transaction.");
        await using var owner = await EnlistAsync(transaction, ct) ?? throw new InvalidOperationException();
        owner.RunSeats.RemoveRange(await owner.RunSeats.Where(row => row.ParticipantId == participantId).ToListAsync(ct));
        await owner.SaveChangesAsync(ct);
    }

    public async Task ClearSeatsAsync(DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Run-seat cleanup requires the shared year-reset transaction.");
        await using var owner = await EnlistAsync(transaction, ct) ?? throw new InvalidOperationException();
        owner.RunSeats.RemoveRange(await owner.RunSeats.ToListAsync(ct));
        await owner.SaveChangesAsync(ct);
    }

    private async Task<ActivitiesDbContext?> EnlistAsync(DbTransaction? transaction, CancellationToken ct)
        => transaction is null ? null : await ModuleDbContexts.EnlistPostgresAsync<ActivitiesDbContext>(transaction, options => new(options, auditRequest), ct);
}
