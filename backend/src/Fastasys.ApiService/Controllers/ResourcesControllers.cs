using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.Controllers;

public record RoomDto(int Id, string Name, string Location, int Capacity, string Description)
{
    public IReadOnlyList<RoomAttributeAssignmentDto> Attributes { get; init; } = [];
    public bool IsBookable { get; init; } = true;
    public int PhotoCount { get; init; }
    public bool AllowsSleeping { get; init; }
    public int? SleepingCapacity { get; init; }
    public string? LodgingRoomType { get; init; }
    public bool IsDefaultLodgingRoom { get; init; }
}

public record RoomFieldsDto(string? Name, string? Location, int? Capacity, string? Description,
    IReadOnlyList<RoomAttributeAssignmentDto?>? Attributes = null, bool? AllowsSleeping = null, int? SleepingCapacity = null,
    bool? IsBookable = null, string? LodgingRoomType = null, bool? IsDefaultLodgingRoom = null, string? LodgingImpactToken = null);

public record RoomAttributeAssignmentDto(int DefinitionId, JsonElement Value);
public record BookingRoomOptionDto(int Id, string Name, string Location);
public record RoomActivityDto(int Id, int ActivityId, string ActivityName, DateTime Start, DateTime End, int? TeamNumber);

[ApiController]
[Route("api/[controller]")]
[AuditChanges]
public class RoomsController(FastasysDbContext db, IOptions<ConventionOptions> convention) : ControllerBase
{
    private const int MaxCapacity = 9999;
    [HttpGet]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomDto>>> GetRooms(CancellationToken ct)
    {
        var rooms = await db.Rooms.AsNoTracking().Include(room => room.Attributes).OrderBy(room => room.Id).ToListAsync(ct);
        var photoCounts = await Photos().GroupBy(item => item.RoomId)
            .Select(group => new { RoomId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.RoomId, group => group.Count, ct);

        return Ok(rooms.Select(room => ToDto(room, photoCounts.GetValueOrDefault(room.Id))));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<RoomDto>> GetRoom(int id, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().Include(item => item.Attributes).SingleOrDefaultAsync(item => item.Id == id, ct);
        if (room is null)
            return NotFound();

        return Ok(ToDto(room, await Photos().CountAsync(item => item.RoomId == id, ct)));
    }

    [HttpGet("{id:int}/activities")]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomActivityDto>>> GetRoomActivities(int id, CancellationToken ct)
    {
        if (!await db.Rooms.AnyAsync(room => room.Id == id, ct))
            return NotFound();

        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        if (year is not (> 1 and < 9999))
            return Ok(Array.Empty<RoomActivityDto>());

        // The convention year is Danish local time; schedules are stored as UTC instants.
        var startOfYear = SignupOpeningRules.CopenhagenToUtc(new DateTime(year.Value, 1, 1));
        var endOfYear = SignupOpeningRules.CopenhagenToUtc(new DateTime(year.Value + 1, 1, 1));

        var runs = db.Runs.AsNoTracking().Where(run =>
            run.Schedule.CancelledAt == null && !run.Schedule.Activity.IsHidden);
        var activities = await runs
            .Where(run => run.RoomId == id
                && run.Schedule.StartTime >= startOfYear
                && run.Schedule.StartTime < endOfYear
                && run.Schedule.EndTime > run.Schedule.StartTime)
            .Select(run => new RoomActivityDto(
                run.Id, run.Schedule.ActivityId, run.Schedule.Activity.Title, run.Schedule.StartTime, run.Schedule.EndTime, run.Number))
            .ToListAsync(ct);
        var extra = await (
            from run in runs
            join block in db.ScheduleBlocks on run.ScheduleId equals block.ScheduleId
            where (block.RoomId ?? run.RoomId) == id && block.StartTime >= startOfYear && block.StartTime < endOfYear
                && (!block.RoomId.HasValue || !run.Schedule.Runs.Any(other => other.Id < run.Id))
            select new RoomActivityDto(run.Id, run.Schedule.ActivityId, run.Schedule.Activity.Title,
                block.StartTime, block.EndTime, block.RoomId.HasValue ? null : run.Number)
        ).ToListAsync(ct);
        return Ok(activities.Concat(extra).OrderBy(row => row.Start).ThenBy(row => row.End)
            .ThenBy(row => row.TeamNumber).ThenBy(row => row.Id).ToList());
    }

    // Editing an activity already grants access to meeting-room choices, not to the full room directory.
    [HttpGet("booking-options")]
    [Authorize(Policy = "ActivityManagement")]
    public async Task<ActionResult<IReadOnlyList<BookingRoomOptionDto>>> GetBookingOptions(CancellationToken ct) =>
        Ok(await db.Rooms.AsNoTracking().Where(room => room.IsBookable).OrderBy(room => room.Id)
            .Select(room => new BookingRoomOptionDto(room.Id, room.Name, room.Location))
            .ToListAsync(ct));

    [HttpPost]
    [Authorize(Policy = "RoomEdit")]
    public Task<ActionResult<RoomDto>> CreateRoom(RoomFieldsDto dto, CancellationToken ct) =>
        SaveRoom(null, dto, ct);

    [HttpPut("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public Task<ActionResult<RoomDto>> UpdateRoom(int id, RoomFieldsDto dto, CancellationToken ct) =>
        SaveRoom(id, dto, ct);

    [HttpGet("{id:int}/lodging-impact")]
    [Authorize(Policy = "RoomEdit")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<LodgingConflict[]>> GetLodgingImpact(int id, int? sleepingCapacity, CancellationToken ct)
    {
        if (sleepingCapacity is < 0 or > MaxCapacity)
            return BadRequest(new { code = "invalid_sleeping_capacity" });
        var room = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct);
        if (room is null)
            return NotFound();

        var current = LodgingPlanner.Capacity(room);
        var target = sleepingCapacity ?? 0;
        var conflicts = target < current ? await CapacityImpact(id, target, ct) : [];
        Response.Headers["X-Lodging-Impact-Token"] = LodgingPlanner.ImpactToken(id, current, target, conflicts);
        return conflicts;
    }

    private async Task<LodgingConflict[]> CapacityImpact(int id, int target, CancellationToken ct)
    {
        var calendar = await LodgingPlanner.ReadCalendar(db, convention.Value, ct);
        return await LodgingPlanner.FindConflicts(db, calendar.Nights, ct, id, target);
    }

    private async Task<ActionResult<RoomDto>> SaveRoom(int? id, RoomFieldsDto dto, CancellationToken ct)
    {
        if (!TryReadFields(dto, out var fields))
            return BadRequest(new { reason = "invalidRoom" });

        await using var transaction = await LodgingWrites.Begin(db, ct);
        try
        {
            var room = id.HasValue
                ? await db.Rooms.Include(item => item.Attributes).SingleOrDefaultAsync(item => item.Id == id, ct)
                : new Room();
            if (room is null)
                return NotFound();

            var allowsSleeping = dto.AllowsSleeping ?? room.AllowsSleeping;
            var sleepingCapacity = allowsSleeping ? dto.SleepingCapacity ?? room.SleepingCapacity : null;
            if (dto.SleepingCapacity is < 0 or > MaxCapacity || allowsSleeping && sleepingCapacity is not (>= 0 and <= MaxCapacity))
                return BadRequest(new { code = "invalid_sleeping_capacity" });

            var roomType = dto.LodgingRoomType is null ? room.LodgingRoomType : dto.LodgingRoomType.Trim().ToLowerInvariant();
            if (roomType == "")
                roomType = null;
            if (roomType is not null && !LodgingPlanner.IsRoomType(roomType))
                return BadRequest(new { code = "invalid_lodging_room_type" });

            var targetCapacity = sleepingCapacity ?? 0;
            var qualifiesAsDefault = roomType == "regular" && targetCapacity > 0;
            if (dto.IsDefaultLodgingRoom == true && !qualifiesAsDefault)
                return BadRequest(new { code = "invalid_default_lodging_room" });
            var isDefault = qualifiesAsDefault && (dto.IsDefaultLodgingRoom ?? room.IsDefaultLodgingRoom);
            if (isDefault && await db.Rooms.AnyAsync(item => item.Id != id && item.IsDefaultLodgingRoom, ct))
                return Conflict(new { code = "lodging_default_already_exists" });

            if (id is int existingId && targetCapacity < LodgingPlanner.Capacity(room))
            {
                var conflicts = await CapacityImpact(existingId, targetCapacity, ct);
                if (conflicts.Length > 0)
                {
                    var impactToken = LodgingPlanner.ImpactToken(existingId, LodgingPlanner.Capacity(room), targetCapacity, conflicts);
                    if (dto.LodgingImpactToken != impactToken)
                        return Conflict(new { code = "lodging_capacity_confirmation_required", conflicts, impactToken });
                }
            }

            if (dto.Attributes is not null && !await TryApplyAttributes(room, dto.Attributes, ct))
                return BadRequest(new { code = "invalid_room_attributes" });

            var photoCount = id is int roomId ? await Photos().CountAsync(item => item.RoomId == roomId, ct) : 0;
            ApplyFields(room, fields);
            if (dto.IsBookable is bool isBookable)
                room.IsBookable = isBookable;
            room.AllowsSleeping = allowsSleeping;
            room.SleepingCapacity = sleepingCapacity;
            room.LodgingRoomType = roomType;
            room.IsDefaultLodgingRoom = isDefault;
            if (!id.HasValue)
                db.Rooms.Add(room);

            await db.SaveChangesAsync(ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return Ok(ToDto(room, photoCount));
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }
        catch (Exception error) when (RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.SerializationFailure)
            || RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.ForeignKeyViolation))
        {
            return Conflict(new { code = "attribute_changed" });
        }
    }

    private async Task<bool> TryApplyAttributes(Room room, IReadOnlyList<RoomAttributeAssignmentDto?> attributes, CancellationToken ct)
    {
        if (attributes.Count > 64 || attributes.Any(item => item is null || item.DefinitionId < 1))
            return false;

        var ids = attributes.Select(item => item!.DefinitionId).Distinct().ToArray();
        if (ids.Length != attributes.Count)
            return false;

        var definitions = await db.RoomAttributeDefinitions.AsNoTracking().Where(definition => ids.Contains(definition.Id))
            .ToDictionaryAsync(definition => definition.Id, ct);
        if (definitions.Count != ids.Length)
            return false;

        var replacement = new Dictionary<int, RoomAttributeValue>();
        foreach (var assignment in attributes)
        {
            var definitionId = assignment!.DefinitionId;
            var value = new RoomAttributeValue { DefinitionId = definitionId };
            var supplied = assignment.Value;
            var definition = definitions[definitionId];
            switch (definition.Type)
            {
                case "boolean" when supplied.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    value.BooleanValue = supplied.GetBoolean();
                    break;
                case "integer" when supplied.ValueKind == JsonValueKind.Number && supplied.TryGetInt32(out var number) && number >= 0:
                    value.IntegerValue = number;
                    break;
                case "text" when supplied.ValueKind == JsonValueKind.String && supplied.GetString()?.Trim() is { Length: > 0 and <= 240 } text:
                    value.TextValue = text;
                    break;
                case "longText" when supplied.ValueKind == JsonValueKind.String && supplied.GetString()?.Trim() is { Length: > 0 and <= 4000 } longText:
                    value.TextValue = longText;
                    break;
                case "dropdown" when supplied.ValueKind == JsonValueKind.String && supplied.TryGetGuid(out var optionId)
                    && RoomAttributeOptions.Read(definition).Any(option => option.Id == optionId):
                    value.TextValue = optionId.ToString();
                    break;
                default:
                    return false;
            }
            replacement.Add(definitionId, value);
        }

        // Validate the entire submitted set first; do not partially change the room.
        foreach (var existing in room.Attributes.ToArray())
        {
            if (replacement.Remove(existing.DefinitionId, out var value))
            {
                existing.BooleanValue = value.BooleanValue;
                existing.IntegerValue = value.IntegerValue;
                existing.TextValue = value.TextValue;
            }
            else
            {
                room.Attributes.Remove(existing);
                db.RoomAttributeValues.Remove(existing);
            }
        }
        foreach (var value in replacement.Values)
            room.Attributes.Add(value);
        return true;
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public async Task<IActionResult> DeleteRoom(int id, CancellationToken ct)
    {
        await using var transaction = await LodgingWrites.Begin(db, ct);
        var room = await db.Rooms.Include(item => item.Attributes).SingleOrDefaultAsync(item => item.Id == id, ct);
        if (room is null)
            return NotFound();

        // Both actual bookings and meeting-room assignments must survive an attempted deletion.
        if (await db.Runs.AnyAsync(run => run.RoomId == id, ct) ||
            await db.Schedules.AnyAsync(schedule => schedule.RoomId == id, ct) ||
            await db.ScheduleBlocks.AnyAsync(block => block.RoomId == id, ct) ||
            await db.LodgingAssignments.AnyAsync(assignment => assignment.RoomId == id, ct))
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

    private static bool TryReadFields(RoomFieldsDto dto, out (string Name, string Location, int Capacity, string Description) fields)
    {
        fields = (dto.Name?.Trim() ?? "", dto.Location?.Trim() ?? "", dto.Capacity ?? -1, dto.Description?.Trim() ?? "");
        return fields.Name.Length is > 0 and <= 160 &&
            fields.Location.Length is > 0 and <= 160 &&
            fields.Capacity is >= 0 and <= MaxCapacity &&
            fields.Description.Length <= 1200;
    }

    private static void ApplyFields(Room room, (string Name, string Location, int Capacity, string Description) fields)
    {
        room.Name = fields.Name;
        room.Location = fields.Location;
        room.Capacity = fields.Capacity;
        room.Description = fields.Description;
    }

    private IQueryable<RoomAttachment> Photos() =>
        db.RoomAttachments.Where(item => item.ContentType == "image/png" || item.ContentType == "image/jpeg");

    private static RoomDto ToDto(Room room, int photoCount) =>
        new(room.Id, room.Name, room.Location, room.Capacity, room.Description)
        {
            IsBookable = room.IsBookable,
            PhotoCount = photoCount,
            AllowsSleeping = room.AllowsSleeping,
            SleepingCapacity = room.SleepingCapacity,
            LodgingRoomType = room.LodgingRoomType,
            IsDefaultLodgingRoom = room.IsDefaultLodgingRoom,
            Attributes = room.Attributes.OrderBy(value => value.DefinitionId).Select(value => new RoomAttributeAssignmentDto(
                value.DefinitionId,
                JsonSerializer.SerializeToElement(value.BooleanValue is bool flag ? (object)flag
                    : value.IntegerValue is int number ? number : value.TextValue))).ToArray(),
        };
}
