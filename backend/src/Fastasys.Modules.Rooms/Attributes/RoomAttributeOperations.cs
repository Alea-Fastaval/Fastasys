using Fastasys.ApiService.Workflows.RoomLodging;
using Fastasys.Modules.Rooms.Persistence;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Rooms.Attributes;

public interface IRoomAttributeOperations
{
    Task<IReadOnlyList<RoomAttributeDefinitionDto>> GetDefinitions(CancellationToken ct);
    Task<RoomOperationResult<object>> DeleteDefinition(int id, CancellationToken ct);
    Task<RoomOperationResult<RoomAttributeDefinitionDto>> SaveDefinition(int? id, SaveRoomAttributeDefinitionDto input, CancellationToken ct);
}

internal sealed class RoomAttributeOperations(RoomsDbContext db) : IRoomAttributeOperations
{
    public async Task<IReadOnlyList<RoomAttributeDefinitionDto>> GetDefinitions(CancellationToken ct)
    {
        var catalog = await db.RoomAttributeDefinitions.AsNoTracking().OrderBy(definition => definition.NameKey).ToListAsync(ct);
        return catalog.Select(ToDto).ToArray();
    }

    public async Task<RoomOperationResult<object>> DeleteDefinition(int id, CancellationToken ct)
    {
        await using var transaction = await LodgingWriteTransaction.Begin(db, ct);
        var definition = await db.RoomAttributeDefinitions.FindAsync([id], ct);
        if (definition is null)
            return new(RoomOperationStatus.NotFound);

        if (await db.RoomAttributeValues.AnyAsync(value => value.DefinitionId == id, ct))
            return new(RoomOperationStatus.Conflict, "attribute_in_use");

        db.RoomAttributeDefinitions.Remove(definition);
        try
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(RoomOperationStatus.NotFound);
        }
        catch (DbUpdateException error) when (RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.ForeignKeyViolation))
        {
            return new(RoomOperationStatus.Conflict, "attribute_in_use");
        }

        return new(RoomOperationStatus.Ok);
    }

    public async Task<RoomOperationResult<RoomAttributeDefinitionDto>> SaveDefinition(int? id, SaveRoomAttributeDefinitionDto input, CancellationToken ct)
    {
        var name = input.Name?.Trim();
        if (name is null || name.Length is 0 or > 100 || input.Type is not ("boolean" or "integer" or "text" or "longText" or "dropdown"))
            return new(RoomOperationStatus.Invalid, "invalid_attribute_definition");

        // Serialize with room edits, which validate the same definitions and options.
        await using var transaction = await LodgingWriteTransaction.Begin(db, ct);
        try
        {
            var definition = id.HasValue ? await db.RoomAttributeDefinitions.FindAsync([id.Value], ct) : new RoomAttributeDefinition();
            if (definition is null)
                return new(RoomOperationStatus.NotFound);
            if (id.HasValue && definition.Type != input.Type &&
                await db.RoomAttributeValues.AnyAsync(value => value.DefinitionId == id, ct))
                return new(RoomOperationStatus.Conflict, "attribute_in_use");

            var existingOptions = RoomAttributeOptions.Read(definition);
            if (!TryReadOptions(input, existingOptions, out var options))
                return new(RoomOperationStatus.Invalid, "invalid_attribute_definition");

            var removedOptions = existingOptions.Select(option => option.Id).Except(options.Select(option => option.Id))
                .Select(id => id.ToString()).ToArray();
            if (removedOptions.Length > 0 && await db.RoomAttributeValues.AnyAsync(value =>
                value.DefinitionId == id && value.TextValue != null && removedOptions.Contains(value.TextValue), ct))
                return new(RoomOperationStatus.Conflict, "attribute_in_use");

            var nameKey = name.ToUpperInvariant();
            if (await db.RoomAttributeDefinitions.AnyAsync(other => other.Id != id && other.NameKey == nameKey, ct))
                return new(RoomOperationStatus.Conflict, "attribute_name_exists");

            definition.Name = name;
            definition.NameKey = nameKey;
            definition.Type = input.Type;
            definition.OptionsJson = options.Count > 0 ? JsonSerializer.Serialize(options) : null;
            if (!id.HasValue)
                db.RoomAttributeDefinitions.Add(definition);
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return new(RoomOperationStatus.Ok, Value: ToDto(definition));
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(RoomOperationStatus.NotFound);
        }
        catch (DbUpdateException error) when (RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.UniqueViolation))
        {
            return new(RoomOperationStatus.Conflict, "attribute_name_exists");
        }
        catch (Exception error) when (RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.SerializationFailure))
        {
            return new(RoomOperationStatus.Conflict, "attribute_changed");
        }
    }

    private static RoomAttributeDefinitionDto ToDto(RoomAttributeDefinition definition) =>
        new(definition.Id, definition.Name, definition.Type, RoomAttributeOptions.Read(definition));

    private static bool TryReadOptions(SaveRoomAttributeDefinitionDto input, IReadOnlyList<RoomAttributeOptionDto> existing,
        out IReadOnlyList<RoomAttributeOptionDto> options)
    {
        options = [];
        if (input.Type != "dropdown")
            return input.Options is null or { Count: 0 };

        var supplied = input.Options ?? existing;
        if (supplied.Count is < 1 or > 50)
            return false;

        var result = new List<RoomAttributeOptionDto>(supplied.Count);
        var ids = new HashSet<Guid>();
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in supplied)
        {
            if (option is null || option.Id == Guid.Empty || option.Label?.Trim() is not { Length: > 0 and <= 100 } label
                || !ids.Add(option.Id) || !labels.Add(label))
                return false;
            result.Add(new RoomAttributeOptionDto(option.Id, label));
        }
        options = result;
        return true;
    }
}

internal static class RoomAttributeOptions
{
    public static IReadOnlyList<RoomAttributeOptionDto> Read(RoomAttributeDefinition definition) =>
        definition.OptionsJson is string json
            ? JsonSerializer.Deserialize<RoomAttributeOptionDto[]>(json) ?? []
            : [];
}

internal static class RoomAttributeWrites
{
    public static bool IsPostgresError(Exception error, string code) =>
        (error as PostgresException ?? error.InnerException as PostgresException)?.SqlState == code;
}
