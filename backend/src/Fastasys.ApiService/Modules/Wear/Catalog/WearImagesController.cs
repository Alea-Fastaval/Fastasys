using System.Security.Claims;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

[ApiController]
[Route("api/wear-images")]
[Authorize]
public class WearImagesController(IWearImages images, ILogger<WearImagesController> logger) : ControllerBase
{
    // The reasons tell the page which message to show
    private static readonly object NotImage = new
    {
        message = "The file must be a PNG, JPEG or GIF image of at most 10 MB",
        reason = "notImage",
    };

    private static readonly object TooLarge = new { message = "The image can be at most 10 MB", reason = "tooLarge" };

    [HttpGet]
    [Authorize(Policy = "WearManagement")]
    public async Task<ActionResult<IEnumerable<WearImageDto>>> GetAll() => Ok(await images.GetAll());

    [HttpGet("{id:int}/file")]
    [Authorize(Policy = "WearView")]
    public async Task<IActionResult> GetFile(int id)
    {
        var image = await images.GetFile(id);
        return image == null ? NotFound(new { message = "Wear image not found" }) : File(image.Data, image.ContentType);
    }

    // "Upload". The previous system refused a file name that was already uploaded ("Der findes allerede en fil med samme navn").
    // The request may be as large as nginx lets through (32 MB, the ID photo's limit too), so an image of up to about
    // 24 MB gets the "too large" answer below; Kestrel's own 413 for a larger request becomes a 500 in the exception
    // handler.
    [HttpPost]
    [Authorize(Policy = "WearManagement")]
    [RequestSizeLimit(32 * 1024 * 1024)]
    public async Task<ActionResult<WearImageDto>> Create([FromBody] CreateWearImageDto dto)
    {
        var fileName = FileNameOf(dto.FileName);
        if (fileName.Length == 0 || fileName.Length > WearImage.MaxFileNameLength)
            return BadRequest(new { message = $"The file name must be 1 to {WearImage.MaxFileNameLength} characters" });

        var data = ImageFiles.FromDataUrl(dto.Data);
        if (data != null && data.Length > ImageFiles.MaxBytes)
            return BadRequest(TooLarge);

        var info = data == null ? null : ImageFiles.Inspect(data);
        if (info == null)
            return BadRequest(NotImage);

        var result = await images.Create(fileName, info.ContentType, data!);
        if (result.Status != WearCatalogStatus.Ok) return Conflict(result.Error);
        logger.LogInformation("Wear image {WearImageId} uploaded by user {UserId}", result.Value!.Id, CurrentUserId());
        return Ok(result.Value);
    }

    // The previous system basename(): only the name, without any folder the browser sent
    public static string FileNameOf(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return string.Empty;

        var slash = name.LastIndexOfAny(['/', '\\']);
        return name[(slash + 1)..];
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
