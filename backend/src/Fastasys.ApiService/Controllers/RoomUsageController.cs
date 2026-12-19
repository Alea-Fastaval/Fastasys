using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

public record RoomUsageBookingDto(
    int RoomId,
    DateTime Start,
    DateTime End,
    bool IsExclusive,
    int? ActivityId,
    string? ActivityName,
    int? TeamNumber
);

public record RoomUsageDto(
    DateOnly? FirstDay,
    DateOnly? LastDay,
    DateOnly? Day,
    DateTime? Start,
    DateTime? End,
    IReadOnlyList<RoomUsageBookingDto> Bookings
);

[ApiController]
[Route("api/rooms/usage")]
[Authorize(Policy = "RoomView")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RoomUsageController(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    TimeProvider clock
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
        // and briefings by themselves are not reservations. Hidden activities still occupy their room,
        // but the room view must not reveal their titles, activity IDs or team numbers.
        var bookings = await db
            .Runs.AsNoTracking()
            .Where(run =>
                run.Schedule.CancelledAt == null
                && run.Schedule.StartTime < end
                && run.Schedule.EndTime > start
                && run.Schedule.EndTime > run.Schedule.StartTime
            )
            .OrderBy(run => run.RoomId)
            .ThenBy(run => run.Schedule.StartTime)
            .ThenBy(run => run.Schedule.EndTime)
            .ThenBy(run => run.Id)
            .Select(run => new RoomUsageBookingDto(
                run.RoomId,
                run.Schedule.StartTime,
                run.Schedule.EndTime,
                run.Schedule.Activity.IsRoomExclusive,
                run.Schedule.Activity.IsHidden ? null : run.Schedule.ActivityId,
                run.Schedule.Activity.IsHidden ? null : run.Schedule.Activity.Title,
                run.Schedule.Activity.IsHidden ? null : run.Number
            ))
            .ToListAsync(ct);

        return Ok(new RoomUsageDto(first, last, selectedDay, start, end, bookings));
    }
}
