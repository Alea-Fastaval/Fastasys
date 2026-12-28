using Fastasys.ApiService.Controllers;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

[ApiController]
[Route("api/wear-types")]
[Authorize]
public class WearTypesController(FastasysDbContext db, ILogger<WearTypesController> logger, IWearTypeOperations catalog) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "WearView")]
    public async Task<ActionResult<IEnumerable<WearTypeSummaryDto>>> GetAll() => Ok(await catalog.GetAll());

    // The participant categories the form's price select offers (WearModel::getAllParticipantCategories; the page
    // sorts them by name)
    [HttpGet("categories")]
    [Authorize(Policy = "WearManagement")]
    public async Task<ActionResult<IEnumerable<ParticipantCategoryDto>>> GetCategories() =>
        Ok(
            await db
                .ParticipantCategories.AsNoTracking()
                .OrderBy(c => c.Id)
                .Select(c => new ParticipantCategoryDto(c.Id, c.Name))
                .ToListAsync()
        );

    [HttpGet("{id:int}")]
    [Authorize(Policy = "WearView")]
    public async Task<ActionResult<WearTypeDto>> Get(int id) => Result(await catalog.Get(id));

    [HttpPost]
    [Authorize(Policy = "WearManagement")]
    public async Task<ActionResult<WearTypeDto>> Create([FromBody] CreateWearTypeDto dto)
    {
        var result = await catalog.Create(dto);
        if (result.Status != WearCatalogStatus.Created) return Result(result);
        logger.LogInformation("Wear type {WearTypeId} created by user {UserId}", result.Value!.Id, CurrentUserId());
        return CreatedAtAction(nameof(Get), new { id = result.Value.Id }, result.Value);
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "WearManagement")]
    public async Task<ActionResult<WearTypeDto>> Update(int id, [FromBody] UpdateWearTypeDto dto)
    {
        var result = await catalog.Update(id, dto);
        if (result.Status == WearCatalogStatus.Ok) logger.LogInformation("Wear type {WearTypeId} updated by user {UserId}", id, CurrentUserId());
        return Result(result);
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "WearManagement")]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await catalog.Delete(id);
        if (result.Status != WearCatalogStatus.Deleted) return Result(result);
        logger.LogInformation("Wear type {WearTypeId} deleted by user {UserId}", id, CurrentUserId());
        return Ok(new { message = "Wear type deleted successfully" });
    }

    [HttpPut("{id:int}/position")]
    [Authorize(Policy = "WearManagement")]
    public async Task<IActionResult> Move(int id, [FromBody] MoveWearTypeDto dto)
    {
        var result = await catalog.Move(id, dto);
        if (result.Status == WearCatalogStatus.NoContent && result.Value is true) logger.LogInformation("Wear type {WearTypeId} moved {Direction} by user {UserId}", id, dto.Direction, CurrentUserId());
        return Result(result);
    }

    private ActionResult Result<T>(WearCatalogResult<T> result) => result.Status switch
    {
        WearCatalogStatus.Ok => Ok(result.Value),
        WearCatalogStatus.NoContent => NoContent(),
        WearCatalogStatus.Invalid => BadRequest(result.Error),
        WearCatalogStatus.Missing => NotFound(result.Error),
        _ => Conflict(result.Error),
    };

    public static IReadOnlyList<IReadOnlyList<WearAttributeDto>> Variants(IEnumerable<WearVariantAttribute> attributes) =>
        WearVariantGroups.Group(attributes.Select(row => (row.Variant, ToDto(row.Attribute))));

    public static WearAttributeDto ToDto(WearAttribute a) => new(a.Id, a.Kind, a.NameDanish, a.NameEnglish, a.Position);

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
