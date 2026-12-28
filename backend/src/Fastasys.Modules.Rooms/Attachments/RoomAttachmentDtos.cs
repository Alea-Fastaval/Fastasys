namespace Fastasys.ApiService.Modules.Rooms.Attachments;

public sealed record RoomAttachmentDto(Guid Id, string FileName, string ContentType, int Size, DateTimeOffset UpdatedAt);

public sealed record RoomUpload(string FileName, string ContentType, byte[] Bytes);
