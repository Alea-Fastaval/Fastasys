using System.Globalization;
using System.Text.Json;
using Fastasys.Modules.Rooms.Persistence;
using Fastasys.Persistence;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Rooms.Maps;

public interface IVenueRoomMaps
{
    Task<IEnumerable<VenueRoomMapDto>> Get(CancellationToken ct);
    Task<VenueMapImage?> Image(string id, CancellationToken ct);
    Task<RoomOperationResult<VenueRoomMapDto>> ReplaceImage(string id, Guid? version, long length, Func<Task<VenueMapImage?>> readImage, CancellationToken ct);
    Task<RoomOperationResult<VenueRoomMapDto>> SaveMarkers(string id, UpdateVenueMapMarkers input, CancellationToken ct);
}

internal sealed class VenueRoomMapOperations(RoomsDbContext db) : IVenueRoomMaps
{
    private const int MaxImage = 8 * 1024 * 1024;

    private static readonly Dictionary<string, HashSet<string>> ReferenceMarkers = new(StringComparer.Ordinal)
    {
        ["mariagerfjord-2026"] = ["B34", "C58", "2.08", "Ottos Kaffekro", "Stillerum", "Ungdomssovesal"],
        ["hobro-2026"] = ["Bar", "Ottos Stue", "Svømmehal", "Skoven", "Sovesal"],
    };

    public async Task<IEnumerable<VenueRoomMapDto>> Get(CancellationToken ct)
    {
        var maps = await db.VenueRoomMaps.AsNoTracking().ToDictionaryAsync(map => map.Id, ct);
        return ReferenceMarkers.Keys.Select(id => Summary(id, maps.GetValueOrDefault(id)));
    }

    public async Task<VenueMapImage?> Image(string id, CancellationToken ct)
    {
        if (!ReferenceMarkers.ContainsKey(id)) return null;
        var image = await db.VenueRoomMapImages.AsNoTracking().SingleOrDefaultAsync(row => row.MapId == id, ct);
        if (image is null) return null;
        return new(image.ContentType, image.Bytes);
    }

    public async Task<RoomOperationResult<VenueRoomMapDto>> ReplaceImage(
        string id, Guid? version, long length, Func<Task<VenueMapImage?>> readImage, CancellationToken ct)
    {
        if (!ReferenceMarkers.ContainsKey(id)) return new(RoomOperationStatus.NotFound);
        if (length is <= 0 or > MaxImage) return new(RoomOperationStatus.Invalid, "Upload a PNG or JPEG up to 8 MiB.");
        var map = await db.VenueRoomMaps.FindAsync([id], ct);
        if (map?.Version != version) return new(RoomOperationStatus.Conflict);

        var upload = await readImage();
        if (upload is null) return new(RoomOperationStatus.Invalid, "Upload a valid PNG or JPEG up to 8000 pixels per side and 32 megapixels.");

        var creating = map is null;
        map ??= AddMap(id);
        var attachment = await db.VenueRoomMapImages.FindAsync([id], ct);
        if (attachment is null)
        {
            attachment = new VenueRoomMapImage { MapId = id };
            db.VenueRoomMapImages.Add(attachment);
        }

        attachment.Bytes = upload.Bytes;
        attachment.ContentType = upload.ContentType;
        map.Version = Guid.NewGuid();
        map.ImageVersion = Guid.NewGuid();
        return await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: creating) ? new(RoomOperationStatus.Ok, Value: Summary(id, map)) : new(RoomOperationStatus.Conflict);
    }

    public async Task<RoomOperationResult<VenueRoomMapDto>> SaveMarkers(string id, UpdateVenueMapMarkers input, CancellationToken ct)
    {
        if (!ReferenceMarkers.TryGetValue(id, out var references)) return new(RoomOperationStatus.NotFound);
        if (input.Markers.Any(marker => marker is null || string.IsNullOrWhiteSpace(marker.Id) ||
                marker.X is < 0 or > 1 || marker.Y is < 0 or > 1) ||
            input.Markers.Select(marker => marker.Id).Distinct(StringComparer.Ordinal).Count() != input.Markers.Length)
            return new(RoomOperationStatus.Invalid, "Markers must have unique identifiers and coordinates from 0 to 1.");

        var map = await db.VenueRoomMaps.FindAsync([id], ct);
        if (map?.Version != input.Version) return new(RoomOperationStatus.Conflict);

        var roomIds = new HashSet<int>();
        foreach (var marker in input.Markers)
        {
            if (references.Contains(marker.Id)) continue;
            if (!TryRoomId(marker.Id, out var roomId))
                return new(RoomOperationStatus.Invalid, "A marker must refer to a room or a reference marker for this venue.");

            roomIds.Add(roomId);
        }

        if (roomIds.Count > 0 && await db.Rooms.CountAsync(room => roomIds.Contains(room.Id), ct) != roomIds.Count)
            return new(RoomOperationStatus.Invalid, "A marker refers to a room that no longer exists.");

        var creating = map is null;
        map ??= AddMap(id);
        map.Version = Guid.NewGuid();
        map.MarkersJson = JsonSerializer.Serialize(input.Markers);
        return await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: creating) ? new(RoomOperationStatus.Ok, Value: Summary(id, map)) : new(RoomOperationStatus.Conflict);
    }

    private VenueRoomMap AddMap(string id)
    {
        var map = new VenueRoomMap { Id = id };
        db.VenueRoomMaps.Add(map);
        return map;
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

}
