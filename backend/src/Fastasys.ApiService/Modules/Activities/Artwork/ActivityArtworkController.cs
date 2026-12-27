using Fastasys.ApiService.Modules.Activities.Contracts;
using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Activities.Artwork;

public sealed record ActivityArtworkDto(
    string AltText, bool IsPublic, Guid Version, string ContentType, int Width, int Height
);

[ApiController]
[Route("api/activities/{id:int}/artwork")]
[Authorize(Policy = "ActivityView")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[AuditChanges]
public sealed class ActivityArtworkController(FastasysDbContext db) : ControllerBase
{
    private const int MaxFile = 8 * 1024 * 1024;
    private const int MaxRequest = MaxFile + 65536;

    [HttpGet]
    public Task<ActionResult<ActivityArtworkDto>> Get(int id, CancellationToken ct) =>
        ActivityArtworkRead.Metadata(db.ActivityArtworks.Where(row => row.ActivityId == id), ct);

    [HttpGet("content")]
    public Task<IActionResult> Content(int id, CancellationToken ct) =>
        ActivityArtworkRead.Content(this, db.ActivityArtworks.Where(row => row.ActivityId == id), ct);

    [HttpPut]
    [Authorize(Policy = "ActivityManagement")]
    [RequestSizeLimit(MaxRequest)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequest, ValueLengthLimit = 1024)]
    public async Task<ActionResult<ActivityArtworkDto>> Replace(
        int id, [Required] IFormFile file, [FromForm] string? altText, [FromForm] bool isPublic, CancellationToken ct
    )
    {
        var description = (altText ?? "").Trim();
        if (description.Length > 250 || description.Any(char.IsControl) || (isPublic && description.Length == 0))
            return BadRequest(new { code = "invalid_activity_artwork_alt" });
        if (file.Length is <= 0 or > MaxFile)
            return BadRequest(new { code = "invalid_activity_artwork" });

        var activity = await db.Activities.Where(row => row.Id == id)
            .Select(row => new { row.IsHidden, row.Type }).SingleOrDefaultAsync(ct);
        if (activity is null)
            return NotFound();
        if (isPublic && (activity.IsHidden || activity.Type == ActivityType.System))
            return Conflict(new { code = "activity_artwork_not_public" });

        var bytes = new byte[(int)file.Length];
        await using var stream = file.OpenReadStream();
        await stream.ReadExactlyAsync(bytes, ct);
        var image = ImageFiles.Inspect(bytes);
        if (image is null || image.Width > 8000 || image.Height > 8000 ||
            image.Width * image.Height > 32_000_000 || !IsRasterImage(bytes, image.ContentType))
            return BadRequest(new { code = "invalid_activity_artwork" });

        // Load and replace the old record only after the new upload has passed validation.
        var artwork = await db.ActivityArtworks.SingleOrDefaultAsync(row => row.ActivityId == id, ct);
        if (artwork is null)
        {
            artwork = new ActivityArtwork { ActivityId = id };
            db.ActivityArtworks.Add(artwork);
        }

        artwork.AltText = description;
        artwork.IsPublic = isPublic;
        artwork.Version = Guid.NewGuid();
        artwork.ContentType = image.ContentType;
        artwork.Width = image.Width;
        artwork.Height = image.Height;
        artwork.Bytes = bytes;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { code = "activity_artwork_changed" });
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { code = "activity_artwork_changed" });
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return NotFound();
        }

        return Ok(ActivityArtworkRead.ToDto(artwork));
    }

    [HttpDelete]
    [Authorize(Policy = "ActivityManagement")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var artwork = await db.ActivityArtworks.SingleOrDefaultAsync(row => row.ActivityId == id, ct);
        if (artwork is null)
            return NoContent();
        db.ActivityArtworks.Remove(artwork);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { code = "activity_artwork_changed" });
        }

        return NoContent();
    }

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
public sealed class PublicActivityArtworkController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    public Task<ActionResult<ActivityArtworkDto>> Get(int id, CancellationToken ct) =>
        ActivityArtworkRead.Metadata(PublicArtwork(id), ct);

    [HttpGet("content")]
    public Task<IActionResult> Content(int id, CancellationToken ct) =>
        ActivityArtworkRead.Content(this, PublicArtwork(id), ct);

    // Mirror signup's public activity visibility, and re-check it on every request.
    private IQueryable<ActivityArtwork> PublicArtwork(int id) => db.ActivityArtworks.Where(row =>
        row.ActivityId == id && row.IsPublic && !row.Activity.IsHidden && row.Activity.Type != ActivityType.System
    );
}

internal static class ActivityArtworkRead
{
    public static ActivityArtworkDto ToDto(ActivityArtwork row) =>
        new(row.AltText, row.IsPublic, row.Version, row.ContentType, row.Width, row.Height);

    public static async Task<ActionResult<ActivityArtworkDto>> Metadata(IQueryable<ActivityArtwork> query, CancellationToken ct) =>
        await query.AsNoTracking().Select(row =>
            new ActivityArtworkDto(row.AltText, row.IsPublic, row.Version, row.ContentType, row.Width, row.Height)
        ).SingleOrDefaultAsync(ct) is { } result ? new OkObjectResult(result) : new NotFoundResult();

    public static async Task<IActionResult> Content(
        ControllerBase controller, IQueryable<ActivityArtwork> query, CancellationToken ct
    )
    {
        var file = await query.AsNoTracking().Select(row => new { row.ContentType, row.Bytes }).SingleOrDefaultAsync(ct);
        if (file is null)
            return controller.NotFound();

        controller.Response.Headers.XContentTypeOptions = "nosniff";
        controller.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return controller.File(file.Bytes, file.ContentType);
    }
}
