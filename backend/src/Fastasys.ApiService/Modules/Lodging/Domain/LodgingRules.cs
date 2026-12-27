using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Modules.Lodging.Domain;

internal sealed record LodgingCalendar(DateOnly[] FullStay, DateOnly[] Nights, DateOnly Checkout, DateOnly[] StatisticsNights);

internal static class LodgingRules
{
    internal const string Assigned = "assigned";
    internal const string NotStaying = "notStaying";
    internal const string Pending = "pending";

    internal static bool EligibleRoom(LodgingParticipant person, LodgingRoom room)
    {
        if (person.Age is < 15)
            return room.RoomType == "family";
        if (room.RoomType == "regular")
            return true; // An explicit planner choice, not a participant preference or bulk assignment.
        if (person.PreferredRoomTypes.Length == 0)
            return true; // Imported records without preferences can still be resolved by a planner.
        return room.RoomType is not null && person.PreferredRoomTypes.Contains(room.RoomType);
    }

    internal static bool EligibleForDefault(LodgingParticipant person) => !person.IsAnnulled && person.Age is >= 15
            && person.GroupId is null && string.IsNullOrWhiteSpace(person.Notes) && string.IsNullOrWhiteSpace(person.SignupNote)
            && person.PreferredRoomTypes is ["regular"];

    internal static DateOnly[] RequestedNights(IEnumerable<SleepingTicketFact> tickets, LodgingCalendar calendar)
    {
        var rows = tickets.ToArray();
        var singleNights = rows.Where(ticket => !ticket.FullEdition).Select(ticket => ticket.Day);
        return (rows.Any(ticket => ticket.FullEdition) ? calendar.FullStay.Concat(singleNights) : singleNights)
            .Distinct().Order().ToArray();
    }

    internal static LodgingConflict[] Conflicts(IEnumerable<(int? RoomId, DateOnly Date)> assigned, IReadOnlyDictionary<int, int> limits) =>
        assigned.Where(row => row.RoomId.HasValue).GroupBy(row => (RoomId: row.RoomId!.Value, row.Date))
            .Select(group =>
            {
                var capacity = limits.GetValueOrDefault(group.Key.RoomId);
                var count = group.Count();
                return new LodgingConflict(group.Key.RoomId, group.Key.Date, capacity, count, count - capacity);
            }).Where(conflict => conflict.Over > 0).OrderBy(conflict => conflict.Date).ThenBy(conflict => conflict.RoomId).ToArray();
}
