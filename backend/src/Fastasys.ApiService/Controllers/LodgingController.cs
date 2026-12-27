using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

[ApiController]
[Authorize]
[Route("api/lodging")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LodgingController(FastasysDbContext db, IOptions<ConventionOptions> convention, IRoomLodgingFacts roomFacts, ITicketLodgingFacts ticketFacts) : ControllerBase
{
    public sealed record AssignmentChanges(LodgingAssignmentDto[]? Changes);
    public sealed record GroupChanges(int[]? ParticipantIds, bool AllowMerge = false);

    [HttpGet]
    public async Task<ActionResult<LodgingSnapshot>> GetPlanner(CancellationToken ct)
    {
        if (!MayView()) return Forbid();
        return await LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, await Calendar(ct), ct);
    }

    [HttpGet("conflicts")]
    public async Task<ActionResult<LodgingConflict[]>> GetConflicts(CancellationToken ct)
    {
        if (!MayView()) return Forbid();
        return await LodgingPlanner.FindConflicts(db, roomFacts, (await Calendar(ct)).Nights, ct);
    }

    [HttpPut("assignments")]
    [AuditChanges]
    public async Task<ActionResult<LodgingSnapshot>> UpdateAssignments(AssignmentChanges request, CancellationToken ct)
    {
        if (!MayEdit()) return Forbid();
        if (request.Changes is not { Length: > 0 and <= 10000 } changes
            || changes.Any(item => item is null)
            || changes.Select(item => (item.ParticipantId, item.Date)).Distinct().Count() != changes.Length)
            return BadRequest(new { code = "invalid_changes" });

        await using var transaction = await LodgingWrites.Begin(db, ct);
        var calendar = await Calendar(ct);
        var nights = calendar.Nights;
        if (nights.Length == 0)
            return Conflict(new { code = "lodging_dates_not_configured" });
        var snapshot = await LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, calendar, ct);
        var rooms = snapshot.Rooms.ToDictionary(room => room.Id);
        var people = snapshot.Participants.ToDictionary(person => person.Id);
        var rows = await LodgingPlanner.Assignments(db, nights).ToListAsync(ct);
        var original = rows.ToDictionary(item => (item.ParticipantId, item.Date));
        var proposed = new Dictionary<(int ParticipantId, DateOnly Date), LodgingAssignment>(original);
        var newOccupancy = new HashSet<(int RoomId, DateOnly Date)>();

        foreach (var item in changes)
        {
            var key = (item.ParticipantId, item.Date);
            var prior = original.GetValueOrDefault(key);
            var eligible = people.TryGetValue(item.ParticipantId, out var person) && person.RequestedNights.Contains(item.Date);
            if (!eligible && !(item.State == LodgingPlanner.Pending && prior is not null))
                return Error(item, "night_not_requested");
            if (item.State == LodgingPlanner.Pending && item.RoomId is null)
            {
                proposed.Remove(key);
                continue;
            }

            if (item.State == LodgingPlanner.Assigned && item.RoomId is { } roomId)
            {
                if (prior?.RoomId == roomId)
                    continue;
                if (!rooms.TryGetValue(roomId, out var room) || room.Capacity <= 0)
                    return Error(item, "room_not_available");
                if (!EligibleRoom(person!, room))
                    return Error(item, "room_type_not_eligible");
                newOccupancy.Add((roomId, item.Date));
            }
            else if (item.State != LodgingPlanner.NotStaying || item.RoomId.HasValue)
                return Error(item, "invalid_assignment");

            proposed[key] = new LodgingAssignment { ParticipantId = item.ParticipantId, Date = item.Date, RoomId = item.RoomId };
        }

        // Permit fixes to existing overbooking; do not let an allocation add anyone to a full room.
        var conflicts = LodgingPlanner.Conflicts(proposed.Values, rooms.ToDictionary(room => room.Key, room => room.Value.Capacity))
            .Where(item => newOccupancy.Contains((item.RoomId, item.Date))).ToArray();
        if (conflicts.Length > 0)
            return Conflict(new { code = "capacity_conflict", conflicts });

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
        var result = await LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, calendar, ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return result;
    }

    [HttpPost("defaults")]
    [AuditChanges]
    public async Task<ActionResult<LodgingSnapshot>> ApplyDefaults(CancellationToken ct)
    {
        if (!MayEdit()) return Forbid();
        await using var transaction = await LodgingWrites.Begin(db, ct);
        var calendar = await Calendar(ct);
        var nights = calendar.Nights;
        if (nights.Length == 0)
            return Conflict(new { code = "lodging_dates_not_configured" });
        var snapshot = await LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, calendar, ct);
        if (snapshot.Rooms.SingleOrDefault(room => room.IsDefault && room.Capacity > 0) is not { } target)
            return Conflict(new { code = "default_room_not_configured" });
        var occupied = snapshot.Assignments.Where(item => item.RoomId == target.Id)
            .GroupBy(item => item.Date).ToDictionary(group => group.Key, group => group.Count());
        var planned = snapshot.Assignments.Select(item => (item.ParticipantId, item.Date)).ToHashSet();
        // Do not move people already assigned or decide cases with notes, linked people or specialty preferences.
        foreach (var person in snapshot.Participants.Where(person => !person.IsAnnulled && person.Age is >= 15
            && person.GroupId is null && string.IsNullOrWhiteSpace(person.Notes) && string.IsNullOrWhiteSpace(person.SignupNote)
            && person.PreferredRoomTypes is ["regular"]).OrderBy(person => person.Id))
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
        var result = await LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, calendar, ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return result;
    }

    [HttpPost("groups")]
    public async Task<ActionResult<LodgingSnapshot>> LinkGroup(GroupChanges request, CancellationToken ct)
    {
        if (!MayEdit()) return Forbid();
        var ids = request.ParticipantIds?.Distinct().ToArray() ?? [];
        if (ids.Length is < 2 or > 1000)
            return BadRequest(new { code = "invalid_group" });
        await using var transaction = await LodgingWrites.Begin(db, ct);
        var calendar = await Calendar(ct);
        var nights = calendar.Nights;
        if (nights.Length == 0)
            return Conflict(new { code = "lodging_dates_not_configured" });
        var snapshot = await LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, calendar, ct);
        var people = snapshot.Participants.Where(person => !person.IsAnnulled && person.RequestedNights.Length > 0)
            .ToDictionary(person => person.Id);
        if (ids.Any(id => !people.ContainsKey(id)))
            return BadRequest(new { code = "invalid_group_member" });

        var linkedGroupIds = ids.Select(id => people[id].GroupId).OfType<int>().Distinct().Order().ToArray();
        if (linkedGroupIds.Length > 1 && !request.AllowMerge)
            return Conflict(new { code = "group_merge_confirmation_required" });
        var start = nights[0];
        var existingMembers = await db.LodgingGroupMembers.Where(member => member.EditionStart == start
            && linkedGroupIds.Contains(member.GroupId)).ToDictionaryAsync(member => member.ParticipantId, ct);
        var target = linkedGroupIds.Length > 0
            ? await db.LodgingGroups.FindAsync([linkedGroupIds[0]], ct)
            : null;

        if (target is null)
        {
            target = new LodgingGroup { EditionStart = start };
            db.LodgingGroups.Add(target);
        }

        foreach (var member in existingMembers.Values)
            member.Group = target;
        foreach (var id in ids.Where(id => !existingMembers.ContainsKey(id)))
            db.LodgingGroupMembers.Add(new LodgingGroupMember { ParticipantId = id, EditionStart = start, Group = target });

        await db.SaveChangesAsync(ct);
        if (linkedGroupIds.Length > 1)
        {
            var redundant = linkedGroupIds[1..];
            db.LodgingGroups.RemoveRange(await db.LodgingGroups.Where(group => redundant.Contains(group.Id)).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
        }
        var result = await LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, calendar, ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return result;
    }

    [HttpDelete("groups/members/{participantId:int}")]
    public async Task<ActionResult<LodgingSnapshot>> UnlinkGroup(int participantId, CancellationToken ct)
    {
        if (!MayEdit()) return Forbid();
        await using var transaction = await LodgingWrites.Begin(db, ct);
        var calendar = await Calendar(ct);
        var nights = calendar.Nights;
        if (nights.Length == 0)
            return Conflict(new { code = "lodging_dates_not_configured" });
        var start = nights[0];
        var member = await db.LodgingGroupMembers.SingleOrDefaultAsync(
            entry => entry.EditionStart == start && entry.ParticipantId == participantId, ct);
        if (member is not null)
        {
            var members = await db.LodgingGroupMembers.Where(entry => entry.GroupId == member.GroupId).ToArrayAsync(ct);
            if (members.Length <= 2)
            {
                db.LodgingGroupMembers.RemoveRange(members);
                var group = await db.LodgingGroups.FindAsync([member.GroupId], ct);
                if (group is not null)
                    db.LodgingGroups.Remove(group);
            }
            else
                db.LodgingGroupMembers.Remove(member);
            await db.SaveChangesAsync(ct);
        }
        var result = await LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, calendar, ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return result;
    }

    private bool MayEdit() => LodgingAccess.MayEdit(User);

    private bool MayView() => LodgingAccess.MayView(User);

    private Task<LodgingPlanner.Calendar> Calendar(CancellationToken ct) =>
        LodgingPlanner.ReadCalendar(db, ticketFacts, convention.Value, ct);

    private BadRequestObjectResult Error(LodgingAssignmentDto item, string code) =>
        BadRequest(new { code, item.ParticipantId, item.Date, item.RoomId });

    private static bool EligibleRoom(LodgingParticipant person, LodgingRoom room)
    {
        if (person.Age is < 15)
            return room.RoomType == "family";
        if (room.RoomType == "regular")
            return true; // An explicit planner choice, not a participant preference or bulk assignment.
        if (person.PreferredRoomTypes.Length == 0)
            return true; // Imported records without preferences can still be resolved by a planner.
        return room.RoomType is not null && person.PreferredRoomTypes.Contains(room.RoomType);
    }
}
