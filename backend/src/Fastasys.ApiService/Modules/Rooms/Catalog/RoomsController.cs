using Fastasys.ApiService.Workflows.RoomLodging;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Rooms.Catalog;

public record BookingRoomOptionDto(int Id, string Name, string Location);

[ApiController]
[Route("api/[controller]")]
[AuditChanges]
public class RoomsController(FastasysDbContext db, IRoomBookingFacts bookingFacts, SaveRoom saveRoom, IRoomActivityProjection activityProjection) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomDto>>> GetRooms(CancellationToken ct)
    {
        var rooms = await db.Rooms.AsNoTracking().Include(room => room.Attributes).OrderBy(room => room.Id).ToListAsync(ct);
        var photoCounts = await RoomCatalogProjection.Photos(db).GroupBy(item => item.RoomId)
            .Select(group => new { RoomId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.RoomId, group => group.Count, ct);

        return Ok(rooms.Select(room => RoomCatalogProjection.ToDto(room, photoCounts.GetValueOrDefault(room.Id))));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<RoomDto>> GetRoom(int id, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().Include(item => item.Attributes).SingleOrDefaultAsync(item => item.Id == id, ct);
        if (room is null)
            return NotFound();

        return Ok(RoomCatalogProjection.ToDto(room, await RoomCatalogProjection.Photos(db).CountAsync(item => item.RoomId == id, ct)));
    }

    [HttpGet("{id:int}/activities")]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomActivityDto>>> GetRoomActivities(int id, CancellationToken ct)
    {
        if (!await db.Rooms.AnyAsync(room => room.Id == id, ct))
            return NotFound();

        return Ok(await activityProjection.ReadAsync(id, ct));
    }

    // Editing an activity already grants access to meeting-room choices, not to the full room directory.
    [HttpGet("booking-options")]
    [Authorize(Policy = "ActivityManagement")]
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
        await using var transaction = await LodgingWriteTransaction.Begin(db, ct);
        var room = await db.Rooms.Include(item => item.Attributes).SingleOrDefaultAsync(item => item.Id == id, ct);
        if (room is null)
            return NotFound();

        // Both actual bookings and meeting-room assignments must survive an attempted deletion.
        if (await activityProjection.IsReferencedAsync(id, ct))
            return RoomInUse();

        db.Rooms.Remove(room);
        try
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }
        catch (DbUpdateException e)
            when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation or "23001" })
        {
            // The database also protects bookings added between the check and the write.
            return RoomInUse();
        }

        return NoContent();
    }

    private IActionResult RoomInUse() => Conflict(new { reason = "roomInUse" });

}
