using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

[ApiController]
[Route("api/wear-attributes")]
[Authorize]
public class WearAttributesController(IWearAttributes attributes, ILogger<WearAttributesController> logger) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "WearView")]
    public async Task<ActionResult<IEnumerable<WearAttributeDto>>> GetAll() => Ok(await attributes.GetAll());

    [HttpPost]
    [Authorize(Policy = "WearManagement")]
    public async Task<ActionResult<WearAttributeDto>> Create([FromBody] CreateWearAttributeDto dto)
    {
        var result = await attributes.Create(dto);
        if (result.Status == WearCatalogStatus.Ok) logger.LogInformation("Wear attribute {AttributeId} created by user {UserId}", result.Value!.Id, CurrentUserId());
        return Result(result);
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "WearManagement")]
    public async Task<ActionResult<WearAttributeDto>> Update(int id, [FromBody] UpdateWearAttributeDto dto)
    {
        var result = await attributes.Update(id, dto);
        if (result.Status == WearCatalogStatus.Ok) logger.LogInformation("Wear attribute {AttributeId} updated by user {UserId}", id, CurrentUserId());
        return Result(result);
    }

    private ActionResult Result(WearCatalogResult<WearAttributeDto> result) => result.Status switch
    {
        WearCatalogStatus.Ok => Ok(result.Value),
        WearCatalogStatus.Missing => NotFound(result.Error),
        _ => BadRequest(result.Error),
    };

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
