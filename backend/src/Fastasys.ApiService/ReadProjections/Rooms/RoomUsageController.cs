using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.ReadProjections.Rooms;

public record RoomUsageBookingDto(
    int RoomId,
    DateTime Start,
    DateTime End,
    bool IsExclusive,
    int? ActivityId,
    string? ActivityName,
    int? TeamNumber,
    ActivityType? ActivityType,
    int? BookingId
);

public record RoomUsageDto(
    DateOnly? FirstDay,
    DateOnly? LastDay,
    DateOnly? Day,
    DateTime? Start,
    DateTime? End,
    IReadOnlyList<RoomUsageBookingDto> Bookings
);

public record RoomUsageMemberDto(string Name, RunSeatRole Role);

public record RoomUsageTeamDto(int Number, string? RoomName, IReadOnlyList<RoomUsageMemberDto> Members);

public record RoomUsageDetailsDto(int SelectedTeamNumber, IReadOnlyList<RoomUsageTeamDto> Teams);

[ApiController]
[Route("api/rooms/usage")]
[Authorize(Policy = "RoomView")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RoomUsageController(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    TimeProvider clock,
    IAuthorizationService authorization
) : ControllerBase
{
    private static readonly TimeOnly DayCutoff = new(4, 0);

    [HttpGet]
    public async Task<ActionResult<RoomUsageDto>> Get([FromQuery] DateOnly? day, CancellationToken ct)
    {
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct);
        if (
            dates.Start is not { } first
            || dates.End is not { } last
            || first.Year <= 1
            || first > last
            || last == DateOnly.MaxValue
        )
            return Ok(new RoomUsageDto(null, null, null, null, null, []));

        var localNow = SignupOpeningRules.UtcToCopenhagen(clock.GetUtcNow().UtcDateTime);
        var today = DateOnly.FromDateTime(localNow.AddHours(-DayCutoff.Hour));
        var selectedDay = day ?? (today >= first && today <= last ? today : first);
        if (selectedDay < first || selectedDay > last)
            return BadRequest();

        var start = SignupOpeningRules.CopenhagenToUtc(selectedDay.ToDateTime(DayCutoff));
        var end = SignupOpeningRules.CopenhagenToUtc(selectedDay.AddDays(1).ToDateTime(DayCutoff));

        // Like the room assignment guard, only actual team reservations occupy rooms. Meeting points
        // and briefings by themselves are not reservations. Hidden activities and occupancy-only readers
        // get a nameless reservation without activity, team or booking identity.
        var mayReadRoster = (await authorization.AuthorizeAsync(User, "ActivityView")).Succeeded;
        var active = db.Runs.AsNoTracking().Where(run => run.Schedule.CancelledAt == null);
        var primary = active.Where(run => run.Room.IsBookable &&
            run.Schedule.StartTime < end && run.Schedule.EndTime > start && run.Schedule.EndTime > run.Schedule.StartTime)
            .Select(run => new RoomUsageBookingDto(
                run.RoomId, run.Schedule.StartTime, run.Schedule.EndTime,
                run.Schedule.Activity.IsRoomExclusive,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Schedule.ActivityId,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Schedule.Activity.Title,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Number,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Schedule.Activity.Type,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Id));
        var bookings = await primary.ToListAsync(ct);
        var continuations = await (
            from run in active
            join block in db.ScheduleBlocks on run.ScheduleId equals block.ScheduleId
            where block.StartTime < end && block.EndTime > start
                && (block.RoomId.HasValue ? block.Room!.IsBookable : run.Room.IsBookable)
                // A shared block room is one booking, linked to the first team for access to the occurrence roster.
                && (!block.RoomId.HasValue || !run.Schedule.Runs.Any(other => other.Id < run.Id))
            select new RoomUsageBookingDto(
                block.RoomId ?? run.RoomId, block.StartTime, block.EndTime,
                run.Schedule.Activity.IsRoomExclusive,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Schedule.ActivityId,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Schedule.Activity.Title,
                run.Schedule.Activity.IsHidden || !mayReadRoster || block.RoomId.HasValue ? null : run.Number,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Schedule.Activity.Type,
                run.Schedule.Activity.IsHidden || !mayReadRoster ? null : run.Id)
        ).ToListAsync(ct);
        bookings.AddRange(continuations);
        bookings = bookings.OrderBy(booking => booking.RoomId).ThenBy(booking => booking.Start)
            .ThenBy(booking => booking.End).ThenBy(booking => booking.BookingId).ToList();

        return Ok(new RoomUsageDto(first, last, selectedDay, start, end, bookings));
    }

    // Match the existing schedule/roster permission, but return only chosen names and seat roles
    // for the selected occurrence. Do not fetch hidden or stale bookings even if the caller has the ID.
    [HttpGet("bookings/{id:int}")]
    [Authorize(Policy = "ActivityView")]
    public async Task<ActionResult<RoomUsageDetailsDto>> GetBooking(int id, CancellationToken ct)
    {
        var booking = await db
            .Runs.AsNoTracking()
            .Where(run =>
                run.Id == id
                && (run.Room.IsBookable || run.Schedule.AdditionalBlocks.Any(block =>
                    block.Room != null && block.Room.IsBookable))
                && run.Schedule.CancelledAt == null
                && !run.Schedule.Activity.IsHidden
                && run.Schedule.EndTime > run.Schedule.StartTime
            )
            .Select(run => new
            {
                run.Number,
                Teams = run
                    .Schedule.Runs.OrderBy(team => team.Number)
                    .Select(team => new
                    {
                        team.Number,
                        RoomName = team.Room.IsBookable ? team.Room.Name : null,
                        Members = team
                            .Seats.OrderBy(seat => seat.Role == RunSeatRole.Player)
                            .ThenBy(seat => seat.SeatNumber)
                            .Select(seat => new
                            {
                                seat.Participant.FirstName,
                                seat.Participant.LastName,
                                seat.Participant.Nickname,
                                seat.Role,
                            })
                            .ToList(),
                    })
                    .ToList(),
            })
            .SingleOrDefaultAsync(ct);

        if (booking == null)
            return NotFound();

        return Ok(
            new RoomUsageDetailsDto(
                booking.Number,
                booking
                    .Teams.Select(team => new RoomUsageTeamDto(
                        team.Number,
                        team.RoomName,
                        team.Members.Select(seat => new RoomUsageMemberDto(
                                Participant.DisplayName(seat.FirstName, seat.LastName, seat.Nickname),
                                seat.Role
                            ))
                            .ToList()
                    ))
                    .ToList()
            )
        );
    }
}
