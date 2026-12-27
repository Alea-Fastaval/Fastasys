using System.ComponentModel.DataAnnotations;
using System.Text;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Rooms.Attachments;

public sealed record RoomAttachmentDto(Guid Id, string FileName, string ContentType, int Size, DateTimeOffset UpdatedAt);

[ApiController]
[Route("api/rooms/{roomId:int}/attachments")]
[Authorize(Policy = "RoomView")]
[AuditChanges]
public sealed class RoomAttachmentsController(FastasysDbContext db) : ControllerBase
{
    private const int MaxFile = 8 * 1024 * 1024;
    private const int MaxRequest = MaxFile + 65536;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RoomAttachmentDto>>> List(int roomId, CancellationToken ct)
    {
        if (!await db.Rooms.AnyAsync(room => room.Id == roomId, ct))
            return NotFound();

        Response.Headers.CacheControl = "private, no-store";
        return Ok(await db.RoomAttachments.AsNoTracking().Where(file => file.RoomId == roomId)
            .OrderBy(file => file.FileName).ThenBy(file => file.Id)
            .Select(file => new RoomAttachmentDto(file.Id, file.FileName, file.ContentType, file.Size, file.UpdatedAt))
            .ToListAsync(ct));
    }

    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Download(int roomId, Guid id, CancellationToken ct)
    {
        var file = await db.RoomAttachments.AsNoTracking()
            .Where(item => item.RoomId == roomId && item.Id == id)
            .Select(item => new { item.FileName, item.ContentType, item.Bytes })
            .SingleOrDefaultAsync(ct);
        if (file is null)
            return NotFound();

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return File(file.Bytes, file.ContentType == "text/plain" ? "text/plain; charset=utf-8" : file.ContentType, file.FileName);
    }

    [HttpPost]
    [Authorize(Policy = "RoomEdit")]
    [RequestSizeLimit(MaxRequest)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequest)]
    public async Task<ActionResult<RoomAttachmentDto>> Add(int roomId, [Required] IFormFile file, CancellationToken ct)
    {
        if (!await db.Rooms.AnyAsync(room => room.Id == roomId, ct))
            return NotFound();

        var upload = await ReadFile(file, ct);
        if (upload is null)
            return BadRequest(new { code = "invalid_room_attachment" });

        var attachment = new RoomAttachment { Id = Guid.NewGuid(), RoomId = roomId };
        Apply(attachment, upload);
        db.RoomAttachments.Add(attachment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return NotFound();
        }

        return CreatedAtAction(nameof(Download), new { roomId, id = attachment.Id }, Summary(attachment));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "RoomEdit")]
    [RequestSizeLimit(MaxRequest)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequest)]
    public async Task<ActionResult<RoomAttachmentDto>> Replace(int roomId, Guid id, [Required] IFormFile file, CancellationToken ct)
    {
        var attachment = await db.RoomAttachments.SingleOrDefaultAsync(item => item.RoomId == roomId && item.Id == id, ct);
        if (attachment is null)
            return NotFound();

        // Do not touch the existing record until the replacement has been fully read and validated.
        var upload = await ReadFile(file, ct);
        if (upload is null)
            return BadRequest(new { code = "invalid_room_attachment" });

        Apply(attachment, upload);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }

        return Ok(Summary(attachment));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "RoomEdit")]
    public async Task<IActionResult> Delete(int roomId, Guid id, CancellationToken ct)
    {
        var attachment = await db.RoomAttachments.SingleOrDefaultAsync(item => item.RoomId == roomId && item.Id == id, ct);
        if (attachment is null)
            return NotFound();

        db.RoomAttachments.Remove(attachment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }

        return NoContent();
    }

    private sealed record Upload(string FileName, string ContentType, byte[] Bytes);

    private static async Task<Upload?> ReadFile(IFormFile file, CancellationToken ct)
    {
        if (file.Length is <= 0 or > MaxFile)
            return null;

        var fileName = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
        if (fileName.Length is 0 or > 180 || fileName.Any(char.IsControl))
            return null;

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".pdf" or ".txt"))
            return null;

        var bytes = new byte[(int)file.Length];
        await using var stream = file.OpenReadStream();
        await stream.ReadExactlyAsync(bytes, ct);

        var contentType = extension switch
        {
            ".png" when IsImage(bytes, "image/png") => "image/png",
            ".jpg" or ".jpeg" when IsImage(bytes, "image/jpeg") => "image/jpeg",
            ".pdf" when IsPdf(bytes) => "application/pdf",
            ".txt" when IsUtf8Text(bytes) => "text/plain",
            _ => null,
        };
        return contentType is null ? null : new Upload(fileName, contentType, bytes);
    }

    private static bool IsImage(ReadOnlySpan<byte> bytes, string contentType)
    {
        var image = ImageFiles.Inspect(bytes);
        if (image is null || image.ContentType != contentType || image.Width > 8000 || image.Height > 8000 ||
            image.Width * image.Height > 32_000_000)
            return false;

        return contentType == "image/png"
            ? bytes.Length >= 45 && bytes[8..16].SequenceEqual("\0\0\0\rIHDR"u8) &&
                bytes[^12..].SequenceEqual(stackalloc byte[] { 0, 0, 0, 0, 0x49, 0x45, 0x4e, 0x44, 0xae, 0x42, 0x60, 0x82 })
            : bytes[^2..].SequenceEqual(stackalloc byte[] { 0xFF, 0xD9 });
    }

    private static bool IsPdf(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 16 || (!bytes.StartsWith("%PDF-1."u8) && !bytes.StartsWith("%PDF-2."u8)) ||
            bytes[7] is < (byte)'0' or > (byte)'9' || bytes[8] is not ((byte)'\n' or (byte)'\r'))
            return false;

        // A lightweight envelope check, not a document parser. PDFs are always offered as downloads.
        var end = bytes.Length;
        while (end > 0 && bytes[end - 1] is 0 or 9 or 10 or 12 or 13 or 32)
            end--;
        return bytes[..end].EndsWith("%%EOF"u8);
    }

    private static bool IsUtf8Text(byte[] bytes)
    {
        try
        {
            var text = StrictUtf8.GetString(bytes);
            return text.All(c => !char.IsControl(c) || c is '\r' or '\n' or '\t');
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static void Apply(RoomAttachment attachment, Upload file)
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
