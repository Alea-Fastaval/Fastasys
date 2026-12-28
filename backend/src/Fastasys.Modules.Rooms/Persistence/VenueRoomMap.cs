using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.Modules.Rooms.Persistence;

[Table("venue_room_maps")]
internal sealed class VenueRoomMap
{
    [MaxLength(40)]
    public string Id { get; set; } = "";

    [ConcurrencyCheck]
    public Guid Version { get; set; }

    public Guid? ImageVersion { get; set; }

    // Null means the venue's original marker positions, not an empty set of markers.
    public string? MarkersJson { get; set; }
}

[Table("venue_room_map_images")]
internal sealed class VenueRoomMapImage
{
    [Key, MaxLength(40)]
    public string MapId { get; set; } = "";

    [MaxLength(16)]
    public string ContentType { get; set; } = "";

    public byte[] Bytes { get; set; } = [];
}
