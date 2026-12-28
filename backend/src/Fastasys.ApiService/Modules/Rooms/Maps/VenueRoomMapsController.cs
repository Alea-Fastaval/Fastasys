using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Rooms.Maps;

[ApiController]
[Route("api/room-maps")]
[Authorize(Policy = "RoomView")]
[AuditChanges]
public sealed class VenueRoomMapsController(IVenueRoomMaps maps) : ControllerBase
{
    private const int MaxImage = 8 * 1024 * 1024;

    [HttpGet]
    public async Task<ActionResult<IEnumerable<VenueRoomMapDto>>> Get(CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await maps.Get(ct));
    }

    [HttpGet("{id}/image")]
    public async Task<IActionResult> Image(string id, CancellationToken ct)
    {
        var image = await maps.Image(id, ct);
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
    public async Task<ActionResult<VenueRoomMapDto>> ReplaceImage(string id, [Required] IFormFile image, [FromForm] Guid? version, CancellationToken ct)
    {
        var result = await maps.ReplaceImage(id, version, image.Length, async () =>
        {
            await using var stream = new MemoryStream((int)image.Length);
            await image.CopyToAsync(stream, ct);
            var bytes = stream.ToArray();
            var contentType = ReadImage(bytes);
            return contentType is null ? null : new VenueMapImage(contentType, bytes);
        }, ct);
        return Outcome(result);
    }

    [HttpPut("{id}/markers")]
    [Authorize(Policy = "RoomMapEdit")]
    [RequestSizeLimit(131072)]
    public async Task<ActionResult<VenueRoomMapDto>> SaveMarkers(string id, UpdateVenueMapMarkers input, CancellationToken ct) =>
        Outcome(await maps.SaveMarkers(id, input, ct));

    private ActionResult<VenueRoomMapDto> Outcome(RoomOperationResult<VenueRoomMapDto> result) =>
        result.Status switch
        {
            RoomOperationStatus.Ok => Ok(result.Value),
            RoomOperationStatus.Invalid => BadRequest(result.Error),
            RoomOperationStatus.NotFound => NotFound(),
            _ => Conflict(),
        };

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
