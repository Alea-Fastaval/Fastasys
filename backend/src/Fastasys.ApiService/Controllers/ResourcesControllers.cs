using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Controllers;

public record RoomDto(int Id, string Name, string Location, int Capacity, string Description);
public record RoomFieldsDto(string? Name, string? Location, int? Capacity, string? Description);
public record BookingRoomOptionDto(int Id, string Name);

[ApiController]
[Route("api/[controller]")]
public class RoomsController(InfosysDbContext db) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomDto>>> GetRooms(CancellationToken ct) =>
        Ok(await db.Rooms.AsNoTracking().OrderBy(room => room.Id)
            .Select(room => new RoomDto(room.Id, room.Name, room.Location, room.Capacity, room.Description))
            .ToListAsync(ct));

    // Editing an activity already grants access to meeting-room choices, not to the full room directory.
    [HttpGet("booking-options")]
    [Authorize(Policy = "ActivityManagement")]
    public async Task<ActionResult<IReadOnlyList<BookingRoomOptionDto>>> GetBookingOptions(CancellationToken ct) =>
        Ok(await db.Rooms.AsNoTracking().OrderBy(room => room.Id)
            .Select(room => new BookingRoomOptionDto(room.Id, room.Name))
            .ToListAsync(ct));

    [HttpPost]
    [Authorize(Policy = "RoomEdit")]
    public async Task<ActionResult<RoomDto>> CreateRoom(RoomFieldsDto dto, CancellationToken ct)
    {
        if (!TryReadFields(dto, out var fields))
            return BadRequest(new { reason = "invalidRoom" });

        var room = new Room();
        ApplyFields(room, fields);
        db.Rooms.Add(room);
        await db.SaveChangesAsync(ct);
        return Ok(ToDto(room));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public async Task<ActionResult<RoomDto>> UpdateRoom(int id, RoomFieldsDto dto, CancellationToken ct)
    {
        if (!TryReadFields(dto, out var fields))
            return BadRequest(new { reason = "invalidRoom" });

        var room = await db.Rooms.FindAsync([id], ct);
        if (room is null)
            return NotFound();

        ApplyFields(room, fields);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }

        return Ok(ToDto(room));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public async Task<IActionResult> DeleteRoom(int id, CancellationToken ct)
    {
        var room = await db.Rooms.FindAsync([id], ct);
        if (room is null)
            return NotFound();

        // Both actual bookings and meeting-room assignments must survive an attempted deletion.
        if (await db.Runs.AnyAsync(run => run.RoomId == id, ct) ||
            await db.Schedules.AnyAsync(schedule => schedule.RoomId == id, ct))
            return RoomInUse();

        db.Rooms.Remove(room);
        try
        {
            await db.SaveChangesAsync(ct);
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

    private static bool TryReadFields(RoomFieldsDto dto, out (string Name, string Location, int Capacity, string Description) fields)
    {
        fields = (dto.Name?.Trim() ?? "", dto.Location?.Trim() ?? "", dto.Capacity ?? -1, dto.Description?.Trim() ?? "");
        return fields.Name.Length is > 0 and <= 160 &&
            fields.Location.Length is > 0 and <= 160 &&
            fields.Capacity >= 0 &&
            fields.Description.Length <= 1200;
    }

    private static void ApplyFields(Room room, (string Name, string Location, int Capacity, string Description) fields)
    {
        room.Name = fields.Name;
        room.Location = fields.Location;
        room.Capacity = fields.Capacity;
        room.Description = fields.Description;
    }

    private static RoomDto ToDto(Room room) =>
        new(room.Id, room.Name, room.Location, room.Capacity, room.Description);
}
