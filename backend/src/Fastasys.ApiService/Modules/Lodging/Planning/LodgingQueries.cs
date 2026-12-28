using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Lodging.Domain;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Lodging.Planning;

public sealed class LodgingQueries(FastasysDbContext db, IOptions<ConventionOptions> convention, IRoomLodgingFacts roomFacts, ITicketLodgingFacts ticketFacts, IParticipantLodgingFacts participantFacts) : ILodgingReadFacts, ILodgingPlanningFacts
{
    public Task<LodgingCalendar> CalendarAsync(CancellationToken ct) => LodgingPlanner.ReadCalendar(db, ticketFacts, convention.Value, ct);
    public Task<LodgingSnapshot> SnapshotAsync(LodgingCalendar calendar, CancellationToken ct) => LodgingPlanner.Snapshot(db, roomFacts, ticketFacts, participantFacts, calendar, ct);
    public async Task<LodgingSnapshot> ReadPlannerAsync(CancellationToken ct) => await SnapshotAsync(await CalendarAsync(ct), ct);
    public async Task<LodgingConflict[]> ReadConflictsAsync(CancellationToken ct) => await LodgingPlanner.FindConflicts(db, roomFacts, (await CalendarAsync(ct)).Nights, ct);
    public async Task<LodgingConflict[]> ReadCapacityImpactAsync(int roomId, int proposedCapacity, CancellationToken ct) =>
        await LodgingPlanner.FindConflicts(db, roomFacts, (await CalendarAsync(ct)).Nights, ct, roomId, proposedCapacity);
    public async Task<LodgingNight[]> ReadAssignedRoomsAsync(int participantId, CancellationToken ct) =>
        await LodgingPlanner.AssignedRooms(db, ticketFacts, await CalendarAsync(ct), participantId, ct);

    public async Task<Dictionary<LodgingSearchCriterion, HashSet<int>>> ReadMatchesAsync(
        LodgingSearchCriterion[] criteria,
        CancellationToken ct
    )
    {
        if (criteria.Length == 0)
            return [];

        var calendar = await CalendarAsync(ct);
        if (calendar.Nights.Length == 0)
            return [];

        var roomIds = criteria.Select(filter => filter.RoomId).Distinct().ToArray();
        var assignments = await LodgingPlanner
            .Assignments(db, calendar.Nights)
            .AsNoTracking()
            .Where(item => item.RoomId.HasValue && roomIds.Contains(item.RoomId.Value))
            .Select(item => new
            {
                item.RoomId,
                item.Date,
                item.ParticipantId,
            })
            .ToListAsync(ct);
        var assignmentsByRoom = assignments.ToLookup(item => item.RoomId);
        return criteria.ToDictionary(
            filter => filter,
            filter =>
                assignmentsByRoom[filter.RoomId]
                    .Where(item => filter.Night is null || item.Date == filter.Night)
                    .Select(item => item.ParticipantId)
                    .ToHashSet()
        );
    }

    public async Task<LodgingSearchOptionsDto> ReadOptionsAsync(CancellationToken ct)
    {
        var calendar = await CalendarAsync(ct);
        if (calendar.Nights.Length == 0)
            return new LodgingSearchOptionsDto([], []);

        var assignedRoomIds = await LodgingPlanner.Assignments(db, calendar.Nights).AsNoTracking()
            .Where(item => item.RoomId.HasValue).Select(item => item.RoomId!.Value).Distinct().ToArrayAsync(ct);
        var rooms = (await roomFacts.ReadPlanningRoomsAsync(assignedRoomIds, ct))
            .Select(room => new LodgingSearchRoomDto(room.Id, room.Name)).ToList();
        return new LodgingSearchOptionsDto(rooms, calendar.Nights);
    }

}
