using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Services;

public sealed record LodgingNight(DateOnly Date, string Room);
public sealed record LodgingRoom(int Id, string Name, string Location, int Capacity, string? RoomType, bool IsDefault);
public sealed record LodgingParticipant(int Id, string Name, int? Age, string? Notes, string? SignupNote,
    DateOnly[] RequestedNights, string[] PreferredRoomTypes, int? GroupId, bool IsAnnulled);
public sealed record LodgingAssignmentDto(int ParticipantId, DateOnly Date, int? RoomId, string State);
public sealed record LodgingConflict(int RoomId, DateOnly Date, int Capacity, int Assigned, int Over);
public sealed record LodgingSnapshot(DateOnly[] Nights, LodgingRoom[] Rooms, LodgingParticipant[] Participants,
    LodgingAssignmentDto[] Assignments, LodgingConflict[] Conflicts, DateOnly[] StatisticsNights);

internal static class LodgingPlanner
{
    internal const string Assigned = "assigned";
    internal const string NotStaying = "notStaying";
    internal const string Pending = "pending";

    public static bool IsRoomType(string type) => type is "regular" or "sober" or "youth" or "organizer" or "family";

    internal sealed record Calendar(DateOnly[] FullStay, DateOnly[] Nights, DateOnly Checkout, DateOnly[] StatisticsNights);

    public static async Task<Calendar> ReadCalendar(
        FastasysDbContext db, ConventionOptions defaults, CancellationToken ct)
    {
        var convention = await ConventionOptions.ReadEffectiveAsync(db, defaults, ct);
        if (convention.Start is not { } start || convention.End is not { } lastDay
            || lastDay < start || lastDay.DayNumber - start.DayNumber > 31)
            return new Calendar([], [], default, []);
        var fullStay = Enumerable.Range(0, lastDay.DayNumber - start.DayNumber).Select(start.AddDays).ToArray();

        // A whole-festival ticket ends on the last day. A separate ticket can explicitly
        // cover the night starting on that day, without extending everybody's stay.
        var hasLastNightTicket = await db.TicketTypes.AsNoTracking().AnyAsync(ticket =>
            ticket.Kind == TicketKind.Sleeping && !ticket.IsAllConvention && ticket.Day == lastDay
            && (ticket.IsOfferedInSignup || db.ParticipantTickets.Any(purchase => purchase.TicketTypeId == ticket.Id)), ct);
        var keepLastNight = hasLastNightTicket
            || await db.LodgingAssignments.AsNoTracking().AnyAsync(row => row.Date == lastDay && row.RoomId != null, ct);
        DateOnly[] allDates = [.. fullStay, lastDay];
        // Sunday reports the night starting Sunday. A final cleanup Monday is not a statistics column;
        // it must not affect the ticket dates or the assignments the planner can manage.
        var statisticsNights = lastDay.DayOfWeek == DayOfWeek.Monday && fullStay.Length > 0
            ? fullStay
            : allDates;
        return new Calendar(fullStay, keepLastNight ? allDates : fullStay, lastDay, statisticsNights);
    }

    public static int Capacity(Room room) => room.AllowsSleeping ? room.SleepingCapacity ?? 0 : 0;

    // Capacity is bound to the actual room and each individual night's occupancy, not a season total or a hall type.
    public static async Task<LodgingConflict[]> FindConflicts(
        FastasysDbContext db, DateOnly[] nights, CancellationToken ct, int? roomId = null, int? proposedCapacity = null)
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
        var capacity = proposedCapacity is int requested && roomId.HasValue
            ? new Dictionary<int, int> { [roomId.Value] = requested }
            : (await db.Rooms.AsNoTracking().Where(room => ids.Contains(room.Id)).ToListAsync(ct))
                .ToDictionary(room => room.Id, Capacity);

        return rows.Where(row => row.Assigned > capacity.GetValueOrDefault(row.RoomId))
            .OrderBy(row => row.Date).ThenBy(row => row.RoomId)
            .Select(row =>
            {
                var limit = capacity.GetValueOrDefault(row.RoomId);
                return new LodgingConflict(row.RoomId, row.Date, limit, row.Assigned, row.Assigned - limit);
            }).ToArray();
    }

    // Not a credential: a confirmation is only valid for the occupancy and capacity the room editor saw.
    public static string ImpactToken(int roomId, int oldCapacity, int newCapacity, IReadOnlyList<LodgingConflict> conflicts)
    {
        var summary = string.Join('|', conflicts.OrderBy(row => row.Date).Select(row =>
            FormattableString.Invariant($"{row.Date:yyyy-MM-dd}:{row.Assigned}")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{roomId}|{oldCapacity}|{newCapacity}|{summary}"))));
    }

    public static async Task<LodgingSnapshot> Snapshot(FastasysDbContext db, Calendar calendar, CancellationToken ct)
    {
        var nights = calendar.Nights;
        var assigned = nights.Length == 0 ? [] : await Assignments(db, nights).AsNoTracking()
            .OrderBy(item => item.ParticipantId).ThenBy(item => item.Date).ToArrayAsync(ct);
        var assignedRoomIds = assigned.Where(item => item.RoomId.HasValue).Select(item => item.RoomId!.Value).Distinct().ToArray();
        var rooms = (await db.Rooms.AsNoTracking()
            .Where(room => room.AllowsSleeping || assignedRoomIds.Contains(room.Id))
            .OrderBy(room => room.Name).ThenBy(room => room.Id).ToArrayAsync(ct))
            .Select(room => new LodgingRoom(room.Id, room.Name, room.Location, Capacity(room), room.LodgingRoomType, room.IsDefaultLodgingRoom))
            .ToArray();

        if (nights.Length == 0)
            return new LodgingSnapshot(nights, rooms, [], [], [], calendar.StatisticsNights);

        var start = nights[0];
        var sleepingTickets = await SleepingTickets(db, calendar).ToListAsync(ct);
        var requested = sleepingTickets.ToLookup(item => item.ParticipantId);
        var groups = await db.LodgingGroupMembers.AsNoTracking().Where(member => member.EditionStart == start)
            .ToDictionaryAsync(member => member.ParticipantId, member => member.GroupId, ct);
        // Keep explicit assignments visible when a participant changes their signup or annuls. They are held
        // until reviewed, rather than automatically reusing the place underneath the lodging planner.
        var participantIds = requested.Select(group => group.Key).Concat(groups.Keys)
            .Concat(assigned.Select(item => item.ParticipantId)).Distinct().ToArray();
        var people = await db.Participants.AsNoTracking().Where(person => participantIds.Contains(person.Id))
            .Select(person => new
            {
                person.Id,
                person.FirstName,
                person.LastName,
                person.Nickname,
                person.BirthDate,
                person.SleepingNote,
                person.CommentNote,
                person.SleepingAreas,
                person.IsAnnulled,
            }).ToArrayAsync(ct);
        var participants = people.Where(person => !person.IsAnnulled || assigned.Any(item => item.ParticipantId == person.Id))
            .Select(person =>
            {
                var preferences = person.SleepingAreas.Select(SignupEngine.SleepingAreaValue).Distinct().ToArray();
                return new LodgingParticipant(person.Id, Participant.DisplayName(person.FirstName, person.LastName, person.Nickname),
                    ParticipantRules.AgeOn(person.BirthDate, start), person.SleepingNote, person.CommentNote,
                    person.IsAnnulled ? [] : RequestedNights(requested[person.Id], calendar), preferences,
                    groups.GetValueOrDefault(person.Id) is var groupId && groupId > 0 ? groupId : null,
                    person.IsAnnulled);
            }).OrderBy(person => person.Name).ThenBy(person => person.Id).ToArray();
        var output = assigned.Select(item => new LodgingAssignmentDto(item.ParticipantId, item.Date, item.RoomId,
            item.RoomId.HasValue ? Assigned : NotStaying)).ToArray();
        var limits = rooms.ToDictionary(room => room.Id, room => room.Capacity);
        var conflicts = Conflicts(assigned, limits);
        return new LodgingSnapshot(nights, rooms, participants, output, conflicts, calendar.StatisticsNights);
    }

    public static IQueryable<LodgingAssignment> Assignments(FastasysDbContext db, DateOnly[] nights)
    {
        var start = nights[0];
        var end = nights[^1];
        return db.LodgingAssignments.Where(item => item.Date >= start && item.Date <= end);
    }

    internal sealed record SleepingTicket(int ParticipantId, DateOnly Day, bool FullEdition);
    public static async Task<LodgingNight[]> AssignedRooms(
        FastasysDbContext db, Calendar calendar, int participantId, CancellationToken ct)
    {
        if (calendar.Nights.Length == 0)
            return [];
        var tickets = await SleepingTickets(db, calendar, participantId).ToArrayAsync(ct);
        var requested = RequestedNights(tickets, calendar);
        if (requested.Length == 0)
            return [];

        return await (from assignment in db.LodgingAssignments.AsNoTracking()
                      join room in db.Rooms.AsNoTracking() on assignment.RoomId equals (int?)room.Id
                      where assignment.ParticipantId == participantId && requested.Contains(assignment.Date)
                      orderby assignment.Date
                      select new LodgingNight(assignment.Date, room.Name)).ToArrayAsync(ct);
    }

    private static IQueryable<SleepingTicket> SleepingTickets(FastasysDbContext db, Calendar calendar, int? participantId = null)
    {
        var start = calendar.Nights[0];
        var checkout = calendar.Checkout;
        var lastNight = calendar.Nights[^1];
        return db.ParticipantTickets.AsNoTracking()
            .Where(row => (participantId == null || row.ParticipantId == participantId)
                && row.TicketType.Kind == TicketKind.Sleeping
                && (row.TicketType.IsAllConvention
                    ? row.TicketType.Day >= start && row.TicketType.Day <= checkout
                    : row.TicketType.Day >= start && row.TicketType.Day <= lastNight))
            .Select(row => new SleepingTicket(row.ParticipantId, row.TicketType.Day, row.TicketType.IsAllConvention));
    }

    private static DateOnly[] RequestedNights(IEnumerable<SleepingTicket> tickets, Calendar calendar)
    {
        var rows = tickets.ToArray();
        var singleNights = rows.Where(ticket => !ticket.FullEdition).Select(ticket => ticket.Day);
        return (rows.Any(ticket => ticket.FullEdition) ? calendar.FullStay.Concat(singleNights) : singleNights)
            .Distinct().Order().ToArray();
    }

    public static LodgingConflict[] Conflicts(IEnumerable<LodgingAssignment> assigned, IReadOnlyDictionary<int, int> limits) =>
        assigned.Where(row => row.RoomId.HasValue).GroupBy(row => (RoomId: row.RoomId!.Value, row.Date))
            .Select(group =>
            {
                var capacity = limits.GetValueOrDefault(group.Key.RoomId);
                var count = group.Count();
                return new LodgingConflict(group.Key.RoomId, group.Key.Date, capacity, count, count - capacity);
            }).Where(conflict => conflict.Over > 0).OrderBy(conflict => conflict.Date).ThenBy(conflict => conflict.RoomId).ToArray();
}
