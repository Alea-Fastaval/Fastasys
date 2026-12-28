using Fastasys.Persistence;
using Fastasys.Modules.Rooms.Persistence;
using System.Text.Json;
using Fastasys.ApiService.Modules.Rooms.Attributes;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Modules.Rooms.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Rooms.Catalog;

public enum SaveRoomStatus
{
    Saved,
    InvalidRoom,
    NotFound,
    InvalidSleepingCapacity,
    InvalidLodgingRoomType,
    InvalidDefaultLodgingRoom,
    DefaultAlreadyExists,
    CapacityConfirmationRequired,
    InvalidAttributes,
    AttributeChanged,
}

public sealed record SaveRoomResult(SaveRoomStatus Status, RoomDto? Room = null,
    RoomCapacityConflict[]? Conflicts = null, string? ImpactToken = null);

public interface SaveRoom
{
    Task<SaveRoomResult> ReadImpactAsync(int id, int? sleepingCapacity, CancellationToken ct);
    Task<SaveRoomResult> ExecuteAsync(int? id, RoomFieldsDto dto, CancellationToken ct);
}

internal sealed class SaveRoomOperations(RoomsDbContext db, IRoomLodgingWriteScope writeScope, RoomContextScope contexts, IRoomLodgingImpact lodgingImpact) : SaveRoom
{
    public async Task<SaveRoomResult> ReadImpactAsync(int id, int? sleepingCapacity, CancellationToken ct)
    {
        if (sleepingCapacity is < 0 or > RoomCatalogRules.MaxCapacity)
            return new(SaveRoomStatus.InvalidSleepingCapacity);
        var room = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct);
        if (room is null)
            return new(SaveRoomStatus.NotFound);

        var current = RoomCatalogRules.EffectiveSleepingCapacity(room.AllowsSleeping, room.SleepingCapacity);
        var target = sleepingCapacity ?? 0;
        var conflicts = target < current ? await CapacityImpact(id, target, ct) : [];
        return new(SaveRoomStatus.Saved, Conflicts: conflicts, ImpactToken: RoomImpactRules.ImpactToken(id, current, target, conflicts));
    }

    private Task<RoomCapacityConflict[]> CapacityImpact(int id, int target, CancellationToken ct) => lodgingImpact.ReadAsync(id, target, ct);

    public async Task<SaveRoomResult> ExecuteAsync(int? id, RoomFieldsDto dto, CancellationToken ct)
    {
        if (!RoomCatalogRules.TryReadFields(dto.Name, dto.Location, dto.Capacity, dto.Description, out var fields))
            return new(SaveRoomStatus.InvalidRoom);

        await using var transaction = await writeScope.BeginAsync(ct);
        await using var shared = await contexts.EnlistAsync(transaction, ct);
        var db = shared;
        try
        {
            var room = id.HasValue
                ? await db.Rooms.Include(item => item.Attributes).SingleOrDefaultAsync(item => item.Id == id, ct)
                : new Room();
            if (room is null)
                return new(SaveRoomStatus.NotFound);

            var allowsSleeping = dto.AllowsSleeping ?? room.AllowsSleeping;
            var sleepingCapacity = allowsSleeping ? dto.SleepingCapacity ?? room.SleepingCapacity : null;
            if (dto.SleepingCapacity is < 0 or > RoomCatalogRules.MaxCapacity || allowsSleeping && sleepingCapacity is not (>= 0 and <= RoomCatalogRules.MaxCapacity))
                return new(SaveRoomStatus.InvalidSleepingCapacity);

            var roomType = dto.LodgingRoomType is null ? room.LodgingRoomType : dto.LodgingRoomType.Trim().ToLowerInvariant();
            if (roomType == "")
                roomType = null;
            if (roomType is not null && !RoomImpactRules.IsRoomType(roomType))
                return new(SaveRoomStatus.InvalidLodgingRoomType);

            var targetCapacity = sleepingCapacity ?? 0;
            var qualifiesAsDefault = roomType == "regular" && targetCapacity > 0;
            if (dto.IsDefaultLodgingRoom == true && !qualifiesAsDefault)
                return new(SaveRoomStatus.InvalidDefaultLodgingRoom);
            var isDefault = qualifiesAsDefault && (dto.IsDefaultLodgingRoom ?? room.IsDefaultLodgingRoom);
            if (isDefault && await db.Rooms.AnyAsync(item => item.Id != id && item.IsDefaultLodgingRoom, ct))
                return new(SaveRoomStatus.DefaultAlreadyExists);

            if (id is int existingId && targetCapacity < RoomCatalogRules.EffectiveSleepingCapacity(room.AllowsSleeping, room.SleepingCapacity))
            {
                var conflicts = await CapacityImpact(existingId, targetCapacity, ct);
                if (conflicts.Length > 0)
                {
                    var impactToken = RoomImpactRules.ImpactToken(existingId, RoomCatalogRules.EffectiveSleepingCapacity(room.AllowsSleeping, room.SleepingCapacity), targetCapacity, conflicts);
                    if (dto.LodgingImpactToken != impactToken)
                        return new(SaveRoomStatus.CapacityConfirmationRequired, Conflicts: conflicts, ImpactToken: impactToken);
                }
            }

            if (dto.Attributes is not null && !await TryApplyAttributes(db, room, dto.Attributes, ct))
                return new(SaveRoomStatus.InvalidAttributes);

            var photoCount = id is int roomId ? await RoomCatalogProjection.Photos(db).CountAsync(item => item.RoomId == roomId, ct) : 0;
            room.Name = fields.Name;
            room.Location = fields.Location;
            room.Capacity = fields.Capacity;
            room.Description = fields.Description;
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
            return new(SaveRoomStatus.Saved, RoomCatalogProjection.ToDto(room, photoCount));
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(SaveRoomStatus.NotFound);
        }
        catch (Exception error) when (RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.SerializationFailure)
            || RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.ForeignKeyViolation))
        {
            return new(SaveRoomStatus.AttributeChanged);
        }
    }

    private static async Task<bool> TryApplyAttributes(RoomsDbContext db, Room room, IReadOnlyList<RoomAttributeAssignmentDto?> attributes, CancellationToken ct)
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

}
