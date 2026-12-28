using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.Modules.Rooms.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Rooms.Attachments;

public interface IRoomAttachments
{
    Task<IReadOnlyList<RoomAttachmentDto>?> List(int roomId, CancellationToken ct);
    Task<RoomUpload?> Download(int roomId, Guid id, CancellationToken ct);
    Task<RoomOperationResult<RoomAttachmentDto>> Add(int roomId, Func<Task<RoomUpload?>> readFile, CancellationToken ct);
    Task<RoomOperationResult<RoomAttachmentDto>> Replace(int roomId, Guid id, Func<Task<RoomUpload?>> readFile, CancellationToken ct);
    Task<RoomOperationResult<object>> Delete(int roomId, Guid id, CancellationToken ct);
}

internal sealed class RoomAttachmentOperations(RoomsDbContext db) : IRoomAttachments
{
    public async Task<IReadOnlyList<RoomAttachmentDto>?> List(int roomId, CancellationToken ct)
    {
        if (!await db.Rooms.AnyAsync(room => room.Id == roomId, ct))
            return null;

        return await db.RoomAttachments.AsNoTracking().Where(file => file.RoomId == roomId)
            .OrderBy(file => file.FileName).ThenBy(file => file.Id)
            .Select(file => new RoomAttachmentDto(file.Id, file.FileName, file.ContentType, file.Size, file.UpdatedAt))
            .ToListAsync(ct);
    }

    public async Task<RoomUpload?> Download(int roomId, Guid id, CancellationToken ct)
    {
        var file = await db.RoomAttachments.AsNoTracking()
            .Where(item => item.RoomId == roomId && item.Id == id)
            .Select(item => new { item.FileName, item.ContentType, item.Bytes })
            .SingleOrDefaultAsync(ct);
        if (file is null)
            return null;

        return new(file.FileName, file.ContentType, file.Bytes);
    }

    public async Task<RoomOperationResult<RoomAttachmentDto>> Add(int roomId, Func<Task<RoomUpload?>> readFile, CancellationToken ct)
    {
        if (!await db.Rooms.AnyAsync(room => room.Id == roomId, ct))
            return new(RoomOperationStatus.NotFound);

        var upload = await readFile();
        if (upload is null)
            return new(RoomOperationStatus.Invalid, "invalid_room_attachment");

        var attachment = new RoomAttachment { Id = Guid.NewGuid(), RoomId = roomId };
        Apply(attachment, upload);
        db.RoomAttachments.Add(attachment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return new(RoomOperationStatus.NotFound);
        }

        return new(RoomOperationStatus.Ok, Value: Summary(attachment));
    }

    public async Task<RoomOperationResult<RoomAttachmentDto>> Replace(int roomId, Guid id, Func<Task<RoomUpload?>> readFile, CancellationToken ct)
    {
        var attachment = await db.RoomAttachments.SingleOrDefaultAsync(item => item.RoomId == roomId && item.Id == id, ct);
        if (attachment is null)
            return new(RoomOperationStatus.NotFound);

        // Do not touch the existing record until the replacement has been fully read and validated.
        var upload = await readFile();
        if (upload is null)
            return new(RoomOperationStatus.Invalid, "invalid_room_attachment");

        Apply(attachment, upload);
        if (!await db.TrySaveOptimisticAsync(ct))
            return new(RoomOperationStatus.NotFound);

        return new(RoomOperationStatus.Ok, Value: Summary(attachment));
    }

    public async Task<RoomOperationResult<object>> Delete(int roomId, Guid id, CancellationToken ct)
    {
        var attachment = await db.RoomAttachments.SingleOrDefaultAsync(item => item.RoomId == roomId && item.Id == id, ct);
        if (attachment is null)
            return new(RoomOperationStatus.NotFound);

        db.RoomAttachments.Remove(attachment);
        if (!await db.TrySaveOptimisticAsync(ct))
            return new(RoomOperationStatus.NotFound);

        return new(RoomOperationStatus.Ok);
    }

    private static void Apply(RoomAttachment attachment, RoomUpload file)
    {
        attachment.FileName = file.FileName;
        attachment.ContentType = file.ContentType;
        attachment.Bytes = file.Bytes;
        attachment.Size = file.Bytes.Length;
        attachment.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static RoomAttachmentDto Summary(RoomAttachment file) =>
        new(file.Id, file.FileName, file.ContentType, file.Size, file.UpdatedAt);
}
