using Fastasys.ApiService.Workflows.RoomLodging;
using System.Data;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Fastasys.ApiService.Modules.Rooms.Attributes;

public record RoomAttributeOptionDto(Guid Id, string Label);
public record RoomAttributeDefinitionDto(int Id, string Name, string Type, IReadOnlyList<RoomAttributeOptionDto> Options);
public record SaveRoomAttributeDefinitionDto(string? Name, string? Type, IReadOnlyList<RoomAttributeOptionDto?>? Options = null);

[ApiController]
[Route("api/room-attributes")]
[AuditChanges]
public class RoomAttributesController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "RoomView")]
    public async Task<ActionResult<IReadOnlyList<RoomAttributeDefinitionDto>>> GetDefinitions(CancellationToken ct)
    {
        var catalog = await db.RoomAttributeDefinitions.AsNoTracking().OrderBy(definition => definition.NameKey).ToListAsync(ct);
        return Ok(catalog.Select(ToDto));
    }

    [HttpPost]
    [Authorize(Policy = "RoomEdit")]
    public Task<ActionResult<RoomAttributeDefinitionDto>> CreateDefinition(SaveRoomAttributeDefinitionDto input, CancellationToken ct) =>
        SaveDefinition(null, input, ct);

    [HttpPut("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public Task<ActionResult<RoomAttributeDefinitionDto>> UpdateDefinition(int id, SaveRoomAttributeDefinitionDto input, CancellationToken ct) =>
        SaveDefinition(id, input, ct);

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "RoomEdit")]
    public async Task<IActionResult> DeleteDefinition(int id, CancellationToken ct)
    {
        await using var transaction = await LodgingWriteTransaction.Begin(db, ct);
        var definition = await db.RoomAttributeDefinitions.FindAsync([id], ct);
        if (definition is null)
            return NotFound();

        if (await db.RoomAttributeValues.AnyAsync(value => value.DefinitionId == id, ct))
            return Conflict(new { code = "attribute_in_use" });

        db.RoomAttributeDefinitions.Remove(definition);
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
        catch (DbUpdateException error) when (RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.ForeignKeyViolation))
        {
            return Conflict(new { code = "attribute_in_use" });
        }

        return NoContent();
    }

    private async Task<ActionResult<RoomAttributeDefinitionDto>> SaveDefinition(int? id, SaveRoomAttributeDefinitionDto input, CancellationToken ct)
    {
        var name = input.Name?.Trim();
        if (name is null || name.Length is 0 or > 100 || input.Type is not ("boolean" or "integer" or "text" or "longText" or "dropdown"))
            return BadRequest(new { code = "invalid_attribute_definition" });

        // Serialize with room edits, which validate the same definitions and options.
        await using var transaction = await LodgingWriteTransaction.Begin(db, ct);
        try
        {
            var definition = id.HasValue ? await db.RoomAttributeDefinitions.FindAsync([id.Value], ct) : new RoomAttributeDefinition();
            if (definition is null)
                return NotFound();
            if (id.HasValue && definition.Type != input.Type &&
                await db.RoomAttributeValues.AnyAsync(value => value.DefinitionId == id, ct))
                return Conflict(new { code = "attribute_in_use" });

            var existingOptions = RoomAttributeOptions.Read(definition);
            if (!TryReadOptions(input, existingOptions, out var options))
                return BadRequest(new { code = "invalid_attribute_definition" });

            var removedOptions = existingOptions.Select(option => option.Id).Except(options.Select(option => option.Id))
                .Select(id => id.ToString()).ToArray();
            if (removedOptions.Length > 0 && await db.RoomAttributeValues.AnyAsync(value =>
                value.DefinitionId == id && value.TextValue != null && removedOptions.Contains(value.TextValue), ct))
                return Conflict(new { code = "attribute_in_use" });

            var nameKey = name.ToUpperInvariant();
            if (await db.RoomAttributeDefinitions.AnyAsync(other => other.Id != id && other.NameKey == nameKey, ct))
                return Conflict(new { code = "attribute_name_exists" });

            definition.Name = name;
            definition.NameKey = nameKey;
            definition.Type = input.Type;
            definition.OptionsJson = options.Count > 0 ? JsonSerializer.Serialize(options) : null;
            if (!id.HasValue)
                db.RoomAttributeDefinitions.Add(definition);
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return Ok(ToDto(definition));
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }
        catch (DbUpdateException error) when (RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.UniqueViolation))
        {
            return Conflict(new { code = "attribute_name_exists" });
        }
        catch (Exception error) when (RoomAttributeWrites.IsPostgresError(error, PostgresErrorCodes.SerializationFailure))
        {
            return Conflict(new { code = "attribute_changed" });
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
    public static async Task<IDbContextTransaction?> Begin(FastasysDbContext db, CancellationToken ct) =>
        db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;

    public static bool IsPostgresError(Exception error, string code) =>
        (error as PostgresException ?? error.InnerException as PostgresException)?.SqlState == code;
}
