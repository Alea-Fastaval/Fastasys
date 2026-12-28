using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Modules.Lodging.Domain;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Lodging.Planning;

internal static class LodgingPlanner
{
    public static async Task<LodgingCalendar> ReadCalendar(
        FastasysDbContext db, ITicketLodgingFacts ticketFacts, ConventionOptions defaults, CancellationToken ct)
    {
        var convention = await ConventionOptions.ReadEffectiveAsync(db, defaults, ct);
        if (convention.Start is not { } start || convention.End is not { } lastDay
            || lastDay < start || lastDay.DayNumber - start.DayNumber > 31)
            return new LodgingCalendar([], [], default, []);
        var fullStay = Enumerable.Range(0, lastDay.DayNumber - start.DayNumber).Select(start.AddDays).ToArray();

        // A whole-festival ticket ends on the last day. A separate ticket can explicitly
        // cover the night starting on that day, without extending everybody's stay.
        var hasLastNightTicket = await ticketFacts.HasLastNightTicketAsync(lastDay, ct);
        var keepLastNight = hasLastNightTicket
            || await db.LodgingAssignments.AsNoTracking().AnyAsync(row => row.Date == lastDay && row.RoomId != null, ct);
        DateOnly[] allDates = [.. fullStay, lastDay];
        // Sunday reports the night starting Sunday. A final cleanup Monday is not a statistics column;
        // it must not affect the ticket dates or the assignments the planner can manage.
        var statisticsNights = lastDay.DayOfWeek == DayOfWeek.Monday && fullStay.Length > 0
            ? fullStay
            : allDates;
        return new LodgingCalendar(fullStay, keepLastNight ? allDates : fullStay, lastDay, statisticsNights);
    }

    // Capacity is bound to the actual room and each individual night's occupancy, not a season total or a hall type.
    public static async Task<LodgingConflict[]> FindConflicts(
        FastasysDbContext db, IRoomLodgingFacts roomFacts, DateOnly[] nights, CancellationToken ct, int? roomId = null, int? proposedCapacity = null)
    {
        if (nights.Length == 0)
            return [];

        var start = nights[0];
        var end = nights[^1];
        var rows = await db.LodgingAssignments.AsNoTracking()
            .Where(item => item.Date >= start && item.Date <= end && item.RoomId != null
                && (roomId == null || item.RoomId == roomId))
            .GroupBy(item => new { RoomId = item.RoomId!.Value, item.Date })
            .Select(group => new { group.Key.RoomId, group.Key.Date, Assigned = group.Count() })
            .ToListAsync(ct);
        var ids = rows.Select(row => row.RoomId).Distinct().ToArray();
        if (ids.Length == 0)
            return [];
        IReadOnlyDictionary<int, int> capacity = proposedCapacity is int requested && roomId.HasValue
            ? new Dictionary<int, int> { [roomId.Value] = requested }
            : await roomFacts.ReadCapacitiesAsync(ids, ct);

        return rows.Where(row => row.Assigned > capacity.GetValueOrDefault(row.RoomId))
            .OrderBy(row => row.Date).ThenBy(row => row.RoomId)
            .Select(row =>
            {
                var limit = capacity.GetValueOrDefault(row.RoomId);
                return new LodgingConflict(row.RoomId, row.Date, limit, row.Assigned, row.Assigned - limit);
            }).ToArray();
    }

    public static async Task<LodgingSnapshot> Snapshot(FastasysDbContext db, IRoomLodgingFacts roomFacts, ITicketLodgingFacts ticketFacts, IParticipantLodgingFacts participantFacts, LodgingCalendar calendar, CancellationToken ct)
    {
        var nights = calendar.Nights;
        var assigned = nights.Length == 0 ? [] : await Assignments(db, nights).AsNoTracking()
            .OrderBy(item => item.ParticipantId).ThenBy(item => item.Date).ToArrayAsync(ct);
        var assignedRoomIds = assigned.Where(item => item.RoomId.HasValue).Select(item => item.RoomId!.Value).Distinct().ToArray();
        var rooms = (await roomFacts.ReadPlanningRoomsAsync(assignedRoomIds, ct))
            .Select(room => new LodgingRoom(room.Id, room.Name, room.Location, room.Capacity, room.RoomType, room.IsDefault))
            .ToArray();

        if (nights.Length == 0)
            return new LodgingSnapshot(nights, rooms, [], [], [], calendar.StatisticsNights);

        var start = nights[0];
        var sleepingTickets = await ticketFacts.ReadSleepingTicketsAsync(calendar.Nights[0], calendar.Checkout, calendar.Nights[^1], null, ct);
        var requested = sleepingTickets.ToLookup(item => item.ParticipantId);
        var groups = await db.LodgingGroupMembers.AsNoTracking().Where(member => member.EditionStart == start)
            .ToDictionaryAsync(member => member.ParticipantId, member => member.GroupId, ct);
        // Keep explicit assignments visible when a participant changes their signup or annuls. They are held
        // until reviewed, rather than automatically reusing the place underneath the lodging planner.
        var participantIds = requested.Select(group => group.Key).Concat(groups.Keys)
            .Concat(assigned.Select(item => item.ParticipantId)).Distinct().ToArray();
        var people = await participantFacts.ReadPlanningPeopleAsync(participantIds, assigned.Select(item => item.ParticipantId).Distinct().ToArray(), start, ct);
        var participants = people
            .Select(person => new LodgingParticipant(person.Id, person.Name, person.Age, person.Notes, person.SignupNote,
                person.IsAnnulled ? [] : LodgingRules.RequestedNights(requested[person.Id].Select(ticket => (ticket.Day, ticket.FullEdition)), calendar), person.PreferredRoomTypes,
                groups.GetValueOrDefault(person.Id) is var groupId && groupId > 0 ? groupId : null, person.IsAnnulled))
            .OrderBy(person => person.Name).ThenBy(person => person.Id).ToArray();
        var output = assigned.Select(item => new LodgingAssignmentDto(item.ParticipantId, item.Date, item.RoomId,
            item.RoomId.HasValue ? LodgingRules.Assigned : LodgingRules.NotStaying)).ToArray();
        var limits = rooms.ToDictionary(room => room.Id, room => room.Capacity);
        var conflicts = LodgingRules.Conflicts(assigned.Select(row => (row.RoomId, row.Date)), limits);
        return new LodgingSnapshot(nights, rooms, participants, output, conflicts, calendar.StatisticsNights);
    }

    public static IQueryable<LodgingAssignment> Assignments(FastasysDbContext db, DateOnly[] nights)
    {
        var start = nights[0];
        var end = nights[^1];
        return db.LodgingAssignments.Where(item => item.Date >= start && item.Date <= end);
    }

    public static async Task<LodgingNight[]> AssignedRooms(
        FastasysDbContext db, ITicketLodgingFacts ticketFacts, LodgingCalendar calendar, int participantId, CancellationToken ct)
    {
        if (calendar.Nights.Length == 0)
            return [];
        var tickets = await ticketFacts.ReadSleepingTicketsAsync(calendar.Nights[0], calendar.Checkout, calendar.Nights[^1], participantId, ct);
        var requested = LodgingRules.RequestedNights(tickets.Select(ticket => (ticket.Day, ticket.FullEdition)), calendar);
        if (requested.Length == 0)
            return [];

        return await (from assignment in db.LodgingAssignments.AsNoTracking()
                      join room in db.Rooms.AsNoTracking() on assignment.RoomId equals (int?)room.Id
                      where assignment.ParticipantId == participantId && requested.Contains(assignment.Date)
                      orderby assignment.Date
                      select new LodgingNight(assignment.Date, room.Name)).ToArrayAsync(ct);
    }

}
