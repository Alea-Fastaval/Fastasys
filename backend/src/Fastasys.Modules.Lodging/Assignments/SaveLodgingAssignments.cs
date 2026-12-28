using Fastasys.Modules.Lodging.Persistence;
using Fastasys.Persistence;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Lodging.Domain;
using Fastasys.ApiService.Modules.Lodging.Planning;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Lodging.Assignments;

public interface SaveLodgingAssignments
{
    Task<LodgingWriteResult> ExecuteAsync(LodgingAssignmentDto[]? requested, CancellationToken ct);
}

internal sealed class SaveLodgingAssignmentsOperations(IRoomLodgingWriteScope writeScope, LodgingContextScope contexts, ILodgingPlanningFacts queries) : SaveLodgingAssignments
{
    public async Task<LodgingWriteResult> ExecuteAsync(LodgingAssignmentDto[]? requested, CancellationToken ct)
    {
        if (requested is not { Length: > 0 and <= 10000 } changes
            || changes.Any(item => item is null)
            || changes.Select(item => (item.ParticipantId, item.Date)).Distinct().Count() != changes.Length)
            return new(LodgingWriteStatus.Invalid, Code: "invalid_changes");

        await using var transaction = await writeScope.BeginAsync(ct);
        await using var db = await contexts.EnlistAsync(transaction, ct);
        var calendar = await queries.CalendarAsync(ct);
        var nights = calendar.Nights;
        if (nights.Length == 0)
            return new(LodgingWriteStatus.Conflict, Code: "lodging_dates_not_configured");
        var snapshot = await queries.SnapshotAsync(calendar, ct);
        var rooms = snapshot.Rooms.ToDictionary(room => room.Id);
        var people = snapshot.Participants.ToDictionary(person => person.Id);
        var start = nights[0];
        var end = nights[^1];
        var rows = await db.LodgingAssignments.Where(item => item.Date >= start && item.Date <= end).ToListAsync(ct);
        var original = rows.ToDictionary(item => (item.ParticipantId, item.Date));
        var proposed = new Dictionary<(int ParticipantId, DateOnly Date), LodgingAssignment>(original);
        var newOccupancy = new HashSet<(int RoomId, DateOnly Date)>();

        foreach (var item in changes)
        {
            var key = (item.ParticipantId, item.Date);
            var prior = original.GetValueOrDefault(key);
            var eligible = people.TryGetValue(item.ParticipantId, out var person) && person.RequestedNights.Contains(item.Date);
            if (!eligible && !(item.State == LodgingRules.Pending && prior is not null))
                return new(LodgingWriteStatus.Invalid, Code: "night_not_requested", Assignment: item);
            if (item.State == LodgingRules.Pending && item.RoomId is null)
            {
                proposed.Remove(key);
                continue;
            }

            if (item.State == LodgingRules.Assigned && item.RoomId is { } roomId)
            {
                if (prior?.RoomId == roomId)
                    continue;
                if (!rooms.TryGetValue(roomId, out var room) || room.Capacity <= 0)
                    return new(LodgingWriteStatus.Invalid, Code: "room_not_available", Assignment: item);
                if (!LodgingRules.EligibleRoom(person!, room))
                    return new(LodgingWriteStatus.Invalid, Code: "room_type_not_eligible", Assignment: item);
                newOccupancy.Add((roomId, item.Date));
            }
            else if (item.State != LodgingRules.NotStaying || item.RoomId.HasValue)
                return new(LodgingWriteStatus.Invalid, Code: "invalid_assignment", Assignment: item);

            proposed[key] = new LodgingAssignment { ParticipantId = item.ParticipantId, Date = item.Date, RoomId = item.RoomId };
        }

        // Permit fixes to existing overbooking; do not let an allocation add anyone to a full room.
        var conflicts = LodgingRules.Conflicts(proposed.Values.Select(row => (row.RoomId, row.Date)), rooms.ToDictionary(room => room.Key, room => room.Value.Capacity))
            .Where(item => newOccupancy.Contains((item.RoomId, item.Date))).ToArray();
        if (conflicts.Length > 0)
            return new(LodgingWriteStatus.Conflict, Code: "capacity_conflict", Conflicts: conflicts);

        foreach (var item in changes)
        {
            var key = (item.ParticipantId, item.Date);
            var next = proposed.GetValueOrDefault(key);
            if (original.TryGetValue(key, out var prior))
            {
                if (next is null)
                    db.LodgingAssignments.Remove(prior);
                else
                    prior.RoomId = next.RoomId;
            }
            else if (next is not null)
                db.LodgingAssignments.Add(next);
        }
        await db.SaveChangesAsync(ct);
        var result = await queries.SnapshotAsync(calendar, ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return new(LodgingWriteStatus.Saved, Snapshot: result);
    }

}
