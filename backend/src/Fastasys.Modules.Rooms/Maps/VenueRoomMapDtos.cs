using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Rooms.Maps;

public sealed record VenueMapMarker([Required, StringLength(100)] string Id, [property: JsonRequired] decimal X, [property: JsonRequired] decimal Y);

public sealed record UpdateVenueMapMarkers(Guid? Version, [Required, MaxLength(500)] VenueMapMarker[] Markers);

public sealed record VenueRoomMapDto(
    string Id, Guid? Version, Guid? ImageVersion, bool HasCustomImage, bool HasCustomMarkers, VenueMapMarker[] Markers);

public sealed record VenueMapImage(string ContentType, byte[] Bytes);
