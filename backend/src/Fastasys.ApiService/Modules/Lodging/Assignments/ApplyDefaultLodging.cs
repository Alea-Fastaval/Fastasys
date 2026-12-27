using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Lodging.Domain;
using Fastasys.ApiService.Modules.Lodging.Planning;
using Fastasys.ApiService.Workflows.RoomLodging;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Lodging.Assignments;

public sealed class ApplyDefaultLodging(FastasysDbContext db, LodgingQueries queries)
{
    public async Task<LodgingWriteResult> ExecuteAsync(CancellationToken ct)
    {
        await using var transaction = await LodgingWriteTransaction.Begin(db, ct);
        var calendar = await queries.CalendarAsync(ct);
        var nights = calendar.Nights;
        if (nights.Length == 0)
            return new(LodgingWriteStatus.Conflict, Code: "lodging_dates_not_configured");
        var snapshot = await queries.SnapshotAsync(calendar, ct);
        if (snapshot.Rooms.SingleOrDefault(room => room.IsDefault && room.Capacity > 0) is not { } target)
            return new(LodgingWriteStatus.Conflict, Code: "default_room_not_configured");
        var occupied = snapshot.Assignments.Where(item => item.RoomId == target.Id)
            .GroupBy(item => item.Date).ToDictionary(group => group.Key, group => group.Count());
        var planned = snapshot.Assignments.Select(item => (item.ParticipantId, item.Date)).ToHashSet();
        // Do not move people already assigned or decide cases with notes, linked people or specialty preferences.
        foreach (var person in snapshot.Participants.Where(LodgingRules.EligibleForDefault).OrderBy(person => person.Id))
        {
            var pending = person.RequestedNights.Where(date => !planned.Contains((person.Id, date))).ToArray();
            if (pending.Length == 0 || pending.Any(date => occupied.GetValueOrDefault(date) >= target.Capacity))
                continue;
            foreach (var date in pending)
            {
                db.LodgingAssignments.Add(new LodgingAssignment { ParticipantId = person.Id, Date = date, RoomId = target.Id });
                occupied[date] = occupied.GetValueOrDefault(date) + 1;
            }
        }
        await db.SaveChangesAsync(ct);
        var result = await queries.SnapshotAsync(calendar, ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return new(LodgingWriteStatus.Saved, Snapshot: result);
    }

}
