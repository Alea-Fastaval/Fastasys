using System.ComponentModel.DataAnnotations;
using System.Text;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Rooms.Attachments;

[ApiController]
[Route("api/rooms/{roomId:int}/attachments")]
[Authorize(Policy = "RoomView")]
[AuditChanges]
public sealed class RoomAttachmentsController(IRoomAttachments attachments) : ControllerBase
{
    private const int MaxFile = 8 * 1024 * 1024;
    private const int MaxRequest = MaxFile + 65536;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RoomAttachmentDto>>> List(int roomId, CancellationToken ct)
    {
        var items = await attachments.List(roomId, ct);
        if (items is null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        return Ok(items);
    }

    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Download(int roomId, Guid id, CancellationToken ct)
    {
        var file = await attachments.Download(roomId, id, ct);
        if (file is null) return NotFound();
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
        var result = await attachments.Add(roomId, () => ReadFile(file, ct), ct);
        return result.Status switch
        {
            RoomOperationStatus.Ok => CreatedAtAction(nameof(Download), new { roomId, id = result.Value!.Id }, result.Value),
            RoomOperationStatus.Invalid => BadRequest(new { code = result.Error }),
            _ => NotFound(),
        };
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "RoomEdit")]
    [RequestSizeLimit(MaxRequest)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequest)]
    public async Task<ActionResult<RoomAttachmentDto>> Replace(int roomId, Guid id, [Required] IFormFile file, CancellationToken ct)
    {
        var result = await attachments.Replace(roomId, id, () => ReadFile(file, ct), ct);
        return result.Status switch
        {
            RoomOperationStatus.Ok => Ok(result.Value),
            RoomOperationStatus.Invalid => BadRequest(new { code = result.Error }),
            _ => NotFound(),
        };
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "RoomEdit")]
    public async Task<IActionResult> Delete(int roomId, Guid id, CancellationToken ct) =>
        (await attachments.Delete(roomId, id, ct)).Status == RoomOperationStatus.Ok ? NoContent() : NotFound();

    private static async Task<RoomUpload?> ReadFile(IFormFile file, CancellationToken ct)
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
        return contentType is null ? null : new RoomUpload(fileName, contentType, bytes);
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

}
