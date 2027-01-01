using Fastasys.ApiService.Data;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Rooms.Catalog;

public record BookingRoomOptionDto(int Id, string Name, string Location);

[ApiController]
[Route("api/[controller]")]
[AuditChanges]
public class RoomsController(IRoomOperations rooms, IRoomBookingFacts bookingFacts, SaveRoom saveRoom, IRoomActivityProjection activityProjection) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomDto>>> GetRooms(CancellationToken ct)
    {
        return Ok(await rooms.ListAsync(ct));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<RoomDto>> GetRoom(int id, CancellationToken ct)
    {
        var room = await rooms.GetAsync(id, ct);
        return room is null ? NotFound() : Ok(room);
    }

    [HttpGet("{id:int}/activities")]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomActivityDto>>> GetRoomActivities(int id, CancellationToken ct)
    {
        if (!await rooms.ExistsAsync(id, ct))
            return NotFound();

        return Ok(await activityProjection.ReadAsync(id, ct));
    }

    // Editing an activity already grants access to meeting-room choices, not to the full room directory.
    [HttpGet("booking-options")]
    [Authorize]
    [ActivityAccess(ActivityAccessMode.Manage)]
    public async Task<ActionResult<IReadOnlyList<BookingRoomOptionDto>>> GetBookingOptions(CancellationToken ct) =>
        Ok((await bookingFacts.ReadBookableRoomsAsync(ct)).OrderBy(room => room.Id)
            .Select(room => new BookingRoomOptionDto(room.Id, room.Name, room.Location)).ToList());

    [HttpPost]
    [Authorize(Policy = "RoomEdit")]
    public Task<ActionResult<RoomDto>> CreateRoom(RoomFieldsDto dto, CancellationToken ct) =>
        SaveRoomAsync(null, dto, ct);

    [HttpPut("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public Task<ActionResult<RoomDto>> UpdateRoom(int id, RoomFieldsDto dto, CancellationToken ct) =>
        SaveRoomAsync(id, dto, ct);

    [HttpGet("{id:int}/lodging-impact")]
    [Authorize(Policy = "RoomEdit")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<RoomCapacityConflict[]>> GetLodgingImpact(int id, int? sleepingCapacity, CancellationToken ct)
    {
        var result = await saveRoom.ReadImpactAsync(id, sleepingCapacity, ct);
        if (result.Status == SaveRoomStatus.InvalidSleepingCapacity)
            return BadRequest(new { code = "invalid_sleeping_capacity" });
        if (result.Status == SaveRoomStatus.NotFound)
            return NotFound();
        Response.Headers["X-Lodging-Impact-Token"] = result.ImpactToken!;
        return result.Conflicts!;
    }

    private async Task<ActionResult<RoomDto>> SaveRoomAsync(int? id, RoomFieldsDto dto, CancellationToken ct)
    {
        var result = await saveRoom.ExecuteAsync(id, dto, ct);
        return result.Status switch
        {
            SaveRoomStatus.Saved => Ok(result.Room),
            SaveRoomStatus.InvalidRoom => BadRequest(new { reason = "invalidRoom" }),
            SaveRoomStatus.NotFound => NotFound(),
            SaveRoomStatus.InvalidSleepingCapacity => BadRequest(new { code = "invalid_sleeping_capacity" }),
            SaveRoomStatus.InvalidLodgingRoomType => BadRequest(new { code = "invalid_lodging_room_type" }),
            SaveRoomStatus.InvalidDefaultLodgingRoom => BadRequest(new { code = "invalid_default_lodging_room" }),
            SaveRoomStatus.DefaultAlreadyExists => Conflict(new { code = "lodging_default_already_exists" }),
            SaveRoomStatus.CapacityConfirmationRequired => Conflict(new { code = "lodging_capacity_confirmation_required", conflicts = result.Conflicts, impactToken = result.ImpactToken }),
            SaveRoomStatus.InvalidAttributes => BadRequest(new { code = "invalid_room_attributes" }),
            SaveRoomStatus.AttributeChanged => Conflict(new { code = "attribute_changed" }),
            _ => throw new InvalidOperationException("Unknown room save outcome."),
        };
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public async Task<IActionResult> DeleteRoom(int id, CancellationToken ct)
    {
        return (await rooms.DeleteAsync(id, ct)) switch
        {
            RoomDeleteStatus.Deleted => NoContent(),
            RoomDeleteStatus.NotFound => NotFound(),
            _ => RoomInUse(),
        };
    }

    private IActionResult RoomInUse() => Conflict(new { reason = "roomInUse" });

}
