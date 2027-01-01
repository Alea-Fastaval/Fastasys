using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Activities.Artwork;

[ApiController]
[Route("api/activities/{id:int}/artwork")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[AuditChanges]
public sealed class ActivityArtworkController(IActivityArtworkOperations artwork, FastasysDbContext db, IOptions<ConventionOptions> convention) : ControllerBase
{
    private const int MaxFile = 8 * 1024 * 1024;
    private const int MaxRequest = MaxFile + 65536;

    [HttpGet]
    [ActivityAccess(ActivityAccessMode.View, ActivityResource.Activity)]
    public Task<ActionResult<ActivityArtworkDto>> Get(int id, CancellationToken ct) =>
        ActivityArtworkRead.Metadata(artwork, id, false, ct);

    [HttpGet("content")]
    [ActivityAccess(ActivityAccessMode.View, ActivityResource.Activity)]
    public Task<IActionResult> Content(int id, CancellationToken ct) =>
        ActivityArtworkRead.Content(this, artwork, id, false, ct);

    [HttpPut]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    [RequestSizeLimit(MaxRequest)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequest, ValueLengthLimit = 1024)]
    public async Task<ActionResult<ActivityArtworkDto>> Replace(int id, [Required] IFormFile file,
        [FromForm] string? altText, [FromForm] bool isPublic, CancellationToken ct)
    {
        var description = (altText ?? "").Trim();
        if (description.Length > 250 || description.Any(char.IsControl) || (isPublic && description.Length == 0))
            return BadRequest(new { code = "invalid_activity_artwork_alt" });
        if (file.Length is <= 0 or > MaxFile)
            return BadRequest(new { code = "invalid_activity_artwork" });

        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        var result = await artwork.Replace(id, description, isPublic, async () =>
        {
            var bytes = new byte[(int)file.Length];
            await using var stream = file.OpenReadStream();
            await stream.ReadExactlyAsync(bytes, ct);
            var image = ImageFiles.Inspect(bytes);
            if (image is null || image.Width > 8000 || image.Height > 8000 ||
                image.Width * image.Height > 32_000_000 || !IsRasterImage(bytes, image.ContentType)) return null;
            return new ActivityArtworkImage(image.ContentType, image.Width, image.Height, bytes);
        }, ct, year);
        return result.Status switch
        {
            ActivityArtworkStatus.Saved => Ok(result.Value),
            ActivityArtworkStatus.NotFound => NotFound(),
            ActivityArtworkStatus.Conflict => Conflict(new { code = result.Error }),
            _ => BadRequest(new { code = result.Error }),
        };
    }

    [HttpDelete]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) =>
        await artwork.Delete(id, ct) ? NoContent() : Conflict(new { code = "activity_artwork_changed" });

    private static bool IsRasterImage(ReadOnlySpan<byte> bytes, string contentType) =>
        contentType switch
        {
            "image/png" => bytes.Length >= 45 &&
                bytes[8..16].SequenceEqual("\0\0\0\rIHDR"u8) &&
                bytes[^12..].SequenceEqual(stackalloc byte[] { 0, 0, 0, 0, 0x49, 0x45, 0x4e, 0x44, 0xae, 0x42, 0x60, 0x82 }),
            "image/jpeg" => bytes[^2..].SequenceEqual(stackalloc byte[] { 0xff, 0xd9 }),
            _ => false,
        };
}

[ApiController]
[Route("api/public/activities/{id:int}/artwork")]
[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicActivityArtworkController(IActivityArtworkOperations artwork) : ControllerBase
{
    [HttpGet]
    public Task<ActionResult<ActivityArtworkDto>> Get(int id, CancellationToken ct) =>
        ActivityArtworkRead.Metadata(artwork, id, true, ct);

    [HttpGet("content")]
    public Task<IActionResult> Content(int id, CancellationToken ct) =>
        ActivityArtworkRead.Content(this, artwork, id, true, ct);
}

internal static class ActivityArtworkRead
{
    internal static async Task<ActionResult<ActivityArtworkDto>> Metadata(IActivityArtworkOperations artwork, int id, bool publicOnly, CancellationToken ct) =>
        await artwork.Metadata(id, publicOnly, ct) is { } result ? new OkObjectResult(result) : new NotFoundResult();

    internal static async Task<IActionResult> Content(ControllerBase controller, IActivityArtworkOperations artwork, int id, bool publicOnly, CancellationToken ct)
    {
        var file = await artwork.Content(id, publicOnly, ct);
        if (file is null) return controller.NotFound();
        controller.Response.Headers.XContentTypeOptions = "nosniff";
        controller.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return controller.File(file.Bytes, file.ContentType);
    }
}
