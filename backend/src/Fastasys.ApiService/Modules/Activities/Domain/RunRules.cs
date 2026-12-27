using Fastasys.ApiService.Modules.Activities.Contracts;

namespace Fastasys.ApiService.Modules.Activities.Domain;

/// <summary>A room booked by a run during its schedule.</summary>
public readonly record struct RoomBooking(int RoomId, DateTime Start, DateTime End, bool IsRoomExclusive);

/// <summary>
/// Business rules for runs (the previous system: hold), their seats (pladser) and the rooms they use (lokaler).
/// </summary>
public static class RunRules
{
    // The previous system Hold::needsGMs: fewer game masters than the activity's spilledere_per_hold
    public static bool NeedsGameMasters(int gameMasters, int gameMastersPerTeam) => gameMasters < gameMastersPerTeam;

    // The previous system Hold::needsGamers: fewer players than the activity's min_deltagere_per_hold
    public static bool NeedsPlayers(int players, int minPlayersPerTeam) => players < minPlayersPerTeam;

    // The previous system Hold::canUseGamers: fewer players than the activity's max_deltagere_per_hold
    public static bool CanUsePlayers(int players, int maxPlayersPerTeam) => players < maxPlayersPerTeam;

    // The previous system Pladser::setDeltagerPlads: a player can only be added while the run can use players,
    // a game master only while the run still needs game masters.
    public static bool HasRoomFor(RunSeatRole role, int players, int gameMasters, int maxPlayersPerTeam, int gameMastersPerTeam) =>
        role == RunSeatRole.Player
            ? CanUsePlayers(players, maxPlayersPerTeam)
            : NeedsGameMasters(gameMasters, gameMastersPerTeam);

    // The previous system Hold::getNextHoldnummer: MAX(holdnummer) + 1 within the schedule, so gaps are never reused
    public static int NextRunNumber(IEnumerable<int> numbersInSchedule) =>
        numbersInSchedule.DefaultIfEmpty(0).Max() + 1;

    // The previous system Pladser::getNextPladsnummer: the first free number counting from 1, so gaps are reused
    public static int NextSeatNumber(IEnumerable<int> seatNumbersInRun)
    {
        var counter = 1;
        foreach (var number in seatNumbersInRun.Order())
        {
            if (number != counter) return counter;
            counter++;
        }

        return counter;
    }

    // The previous system Lokaler::isOccupiedBetween. A booking only blocks the room when it overlaps the period and
    // either the new activity or the booked one fills the room (lokale_eksklusiv). The previous system also treats rooms
    // marked "kan_bookes = nej" as occupied; Fastasys rooms have no such flag yet.
    public static bool IsRoomOccupied(int roomId, DateTime start, DateTime end, bool isRoomExclusive, IEnumerable<RoomBooking> bookings)
    {
        foreach (var booking in bookings)
        {
            if (booking.RoomId != roomId) continue;

            if (Overlaps(booking.Start, booking.End, start, end) && (isRoomExclusive || booking.IsRoomExclusive)) return true;
        }

        return false;
    }

    // The overlap test the previous system writes out in Lokaler::isOccupiedBetween (a = the booking, b = the new period) and in
    // Deltagere::isBusyBetween (a = the new period, b = a busy one): a starts inside b, ends inside b, or covers b.
    // Periods that only touch don't overlap.
    public static bool Overlaps(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd) =>
        ActivitySignupRules.Overlaps(aStart, aEnd, bStart, bEnd);
    // Existing busy-period rule; overlap excludes periods that only touch.
    public static bool IsBusyBetween(IEnumerable<(DateTime Start, DateTime End)> busyPeriods, DateTime start, DateTime end) =>
        busyPeriods.Any(busy => Overlaps(start, end, busy.Start, busy.End));
}
