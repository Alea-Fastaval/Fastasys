using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Rooms.Maps;

public sealed record VenueMapMarker([Required, StringLength(100)] string Id, [property: JsonRequired] decimal X, [property: JsonRequired] decimal Y);

public sealed record UpdateVenueMapMarkers(Guid? Version, [Required, MaxLength(500)] VenueMapMarker[] Markers);

public sealed record VenueRoomMapDto(
    string Id, Guid? Version, Guid? ImageVersion, bool HasCustomImage, bool HasCustomMarkers, VenueMapMarker[] Markers);

[ApiController]
[Route("api/room-maps")]
[Authorize(Policy = "RoomView")]
[AuditChanges]
public sealed class VenueRoomMapsController(FastasysDbContext db) : ControllerBase
{
    private const int MaxImage = 8 * 1024 * 1024;

    private static readonly Dictionary<string, HashSet<string>> ReferenceMarkers = new(StringComparer.Ordinal)
    {
        ["mariagerfjord-2026"] = ["B34", "C58", "2.08", "Ottos Kaffekro", "Stillerum", "Ungdomssovesal"],
        ["hobro-2026"] = ["Bar", "Ottos Stue", "Svømmehal", "Skoven", "Sovesal"],
    };

    [HttpGet]
    public async Task<ActionResult<IEnumerable<VenueRoomMapDto>>> Get(CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        var maps = await db.VenueRoomMaps.AsNoTracking().ToDictionaryAsync(map => map.Id, ct);
        return Ok(ReferenceMarkers.Keys.Select(id => Summary(id, maps.GetValueOrDefault(id))));
    }

    [HttpGet("{id}/image")]
    public async Task<IActionResult> Image(string id, CancellationToken ct)
    {
        if (!ReferenceMarkers.ContainsKey(id)) return NotFound();
        var image = await db.VenueRoomMapImages.AsNoTracking().SingleOrDefaultAsync(row => row.MapId == id, ct);
        if (image is null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return File(image.Bytes, image.ContentType);
    }

    [HttpPut("{id}/image")]
    [Authorize(Policy = "RoomMapEdit")]
    [RequestSizeLimit(MaxImage + 65536)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxImage + 65536)]
    public async Task<ActionResult<VenueRoomMapDto>> ReplaceImage(
        string id, [Required] IFormFile image, [FromForm] Guid? version, CancellationToken ct)
    {
        if (!ReferenceMarkers.ContainsKey(id)) return NotFound();
        if (image.Length is <= 0 or > MaxImage) return BadRequest("Upload a PNG or JPEG up to 8 MiB.");
        var map = await db.VenueRoomMaps.FindAsync([id], ct);
        if (map?.Version != version) return Conflict();

        await using var stream = new MemoryStream((int)image.Length);
        await image.CopyToAsync(stream, ct);
        var bytes = stream.ToArray();
        var contentType = ReadImage(bytes);
        if (contentType is null) return BadRequest("Upload a valid PNG or JPEG up to 8000 pixels per side and 32 megapixels.");

        var creating = map is null;
        map ??= AddMap(id);
        var attachment = await db.VenueRoomMapImages.FindAsync([id], ct);
        if (attachment is null)
        {
            attachment = new VenueRoomMapImage { MapId = id };
            db.VenueRoomMapImages.Add(attachment);
        }

        attachment.Bytes = bytes;
        attachment.ContentType = contentType;
        map.Version = Guid.NewGuid();
        map.ImageVersion = Guid.NewGuid();
        return await Store(creating, ct) ? Ok(Summary(id, map)) : Conflict();
    }

    [HttpPut("{id}/markers")]
    [Authorize(Policy = "RoomMapEdit")]
    [RequestSizeLimit(131072)]
    public async Task<ActionResult<VenueRoomMapDto>> SaveMarkers(string id, UpdateVenueMapMarkers input, CancellationToken ct)
    {
        if (!ReferenceMarkers.TryGetValue(id, out var references)) return NotFound();
        if (input.Markers.Any(marker => marker is null || string.IsNullOrWhiteSpace(marker.Id) ||
                marker.X is < 0 or > 1 || marker.Y is < 0 or > 1) ||
            input.Markers.Select(marker => marker.Id).Distinct(StringComparer.Ordinal).Count() != input.Markers.Length)
            return BadRequest("Markers must have unique identifiers and coordinates from 0 to 1.");

        var map = await db.VenueRoomMaps.FindAsync([id], ct);
        if (map?.Version != input.Version) return Conflict();

        var roomIds = new HashSet<int>();
        foreach (var marker in input.Markers)
        {
            if (references.Contains(marker.Id)) continue;
            if (!TryRoomId(marker.Id, out var roomId))
                return BadRequest("A marker must refer to a room or a reference marker for this venue.");

            roomIds.Add(roomId);
        }

        if (roomIds.Count > 0 && await db.Rooms.CountAsync(room => roomIds.Contains(room.Id), ct) != roomIds.Count)
            return BadRequest("A marker refers to a room that no longer exists.");

        var creating = map is null;
        map ??= AddMap(id);
        map.Version = Guid.NewGuid();
        map.MarkersJson = JsonSerializer.Serialize(input.Markers);
        return await Store(creating, ct) ? Ok(Summary(id, map)) : Conflict();
    }

    private VenueRoomMap AddMap(string id)
    {
        var map = new VenueRoomMap { Id = id };
        db.VenueRoomMaps.Add(map);
        return map;
    }

    private async Task<bool> Store(bool creating, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException e) when (creating && e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    private static VenueRoomMapDto Summary(string id, VenueRoomMap? map) =>
        new(id, map?.Version, map?.ImageVersion, map?.ImageVersion is not null, map?.MarkersJson is not null,
            map?.MarkersJson is { } json ? JsonSerializer.Deserialize<VenueMapMarker[]>(json) ?? [] : []);

    private static bool TryRoomId(string id, out int roomId)
    {
        roomId = 0;
        return id.StartsWith("room:", StringComparison.Ordinal) &&
            int.TryParse(id.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out roomId) &&
            roomId > 0 && id.AsSpan(5).SequenceEqual(roomId.ToString(CultureInfo.InvariantCulture));
    }

    private static string? ReadImage(ReadOnlySpan<byte> bytes)
    {
        var info = ImageFiles.Inspect(bytes);
        if (info is null || info.Width > 8000 || info.Height > 8000 || info.Width * info.Height > 32_000_000)
            return null;

        return info.ContentType switch
        {
            "image/png" when bytes.Length >= 45 &&
                bytes[8..16].SequenceEqual("\0\0\0\rIHDR"u8) &&
                bytes[^12..].SequenceEqual(stackalloc byte[] { 0, 0, 0, 0, 0x49, 0x45, 0x4e, 0x44, 0xae, 0x42, 0x60, 0x82 }) => "image/png",
            "image/jpeg" when bytes[^2..].SequenceEqual(stackalloc byte[] { 0xFF, 0xD9 }) => "image/jpeg",
            _ => null,
        };
    }
}
