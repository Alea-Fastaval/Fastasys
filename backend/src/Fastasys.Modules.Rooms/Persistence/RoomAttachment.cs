using System.ComponentModel.DataAnnotations;

namespace Fastasys.Modules.Rooms.Persistence;

internal sealed class RoomAttachment
{
    public Guid Id { get; set; }
    public int RoomId { get; set; }

    [MaxLength(180)]
    public string FileName { get; set; } = "";

    [MaxLength(32)]
    public string ContentType { get; set; } = "";

    public int Size { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Bytes { get; set; } = [];
}
