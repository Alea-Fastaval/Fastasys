using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Participants.IdCards;

[ApiController]
[Route("api/id-card-templates")]
[Authorize(Policy = "ParticipantManagement")]
public class IdCardTemplatesController(IIdCardTemplateOperations templates, ILogger<IdCardTemplatesController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<IdCardTemplateDto>>> GetAll() => Ok(await templates.ListAsync());

    [HttpGet("{id:int}")]
    public async Task<ActionResult<IdCardTemplateDto>> Get(int id)
    {
        var template = await templates.GetAsync(id);
        return template == null ? NotFound(new { message = "Template not found" }) : Ok(template);
    }

    [HttpGet("{id:int}/background")]
    public async Task<IActionResult> GetBackground(int id)
    {
        var background = await templates.BackgroundAsync(id);
        return background == null ? NotFound(new { message = "No background" }) : File(background.Bytes, background.ContentType);
    }

    [HttpPost]
    public async Task<ActionResult<IdCardTemplateDto>> Create([FromBody] CreateIdCardTemplateDto dto)
    {
        var result = await templates.CreateAsync(dto);
        if (result.Status != IdCardTemplateStatus.Saved) return Refusal(result);
        logger.LogInformation("ID card template {TemplateId} created by user {UserId}", result.Template!.Id, CurrentUserId());
        return CreatedAtAction(nameof(Get), new { id = result.Template.Id }, result.Template);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<IdCardTemplateDto>> Update(int id, [FromBody] UpdateIdCardTemplateDto dto)
    {
        var result = await templates.UpdateAsync(id, dto);
        if (result.Status != IdCardTemplateStatus.Saved) return Refusal(result);
        logger.LogInformation("ID card template {TemplateId} updated by user {UserId}", id, CurrentUserId());
        return Ok(result.Template);
    }

    [HttpPut("{id:int}/background")]
    [RequestSizeLimit(16 * 1024 * 1024)]
    public async Task<ActionResult<IdCardTemplateDto>> UpdateBackground(int id, [FromBody] IdCardBackgroundDto dto)
    {
        var result = await templates.UpdateBackgroundAsync(id, dto);
        if (result.Status != IdCardTemplateStatus.Saved) return Refusal(result);
        logger.LogInformation("ID card template {TemplateId} got a new background from user {UserId}", id, CurrentUserId());
        return Ok(result.Template);
    }

    [HttpPost("{id:int}/copy")]
    public async Task<ActionResult<IdCardTemplateDto>> Copy(int id)
    {
        var result = await templates.CopyAsync(id);
        if (result.Status != IdCardTemplateStatus.Saved) return Refusal(result);
        logger.LogInformation("ID card template {TemplateId} copied to {CopyId} by user {UserId}", id, result.Template!.Id, CurrentUserId());
        return CreatedAtAction(nameof(Get), new { id = result.Template.Id }, result.Template);
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (!await templates.DeleteAsync(id)) return NotFound(new { message = "Template not found" });
        logger.LogInformation("ID card template {TemplateId} deleted by user {UserId}", id, CurrentUserId());
        return NoContent();
    }

    [HttpGet("categories")]
    public async Task<ActionResult<IReadOnlyList<CategoryIdCardTemplateDto>>> GetCategories() => Ok(await templates.CategoriesAsync());

    [HttpPut("categories/{categoryId:int}")]
    public async Task<IActionResult> UpdateCategory(int categoryId, [FromBody] UpdateCategoryIdCardTemplateDto dto)
    {
        var result = await templates.UpdateCategoryAsync(categoryId, dto);
        if (result.Status != IdCardTemplateStatus.Saved) return Refusal(result);
        logger.LogInformation("Category {CategoryId}'s ID card template set to {TemplateId} by user {UserId}", categoryId, dto.TemplateId is 0 ? null : dto.TemplateId, CurrentUserId());
        return NoContent();
    }

    private ObjectResult Refusal(IdCardTemplateResult result) => result.Status == IdCardTemplateStatus.NotFound
        ? NotFound(new { message = result.Message })
        : BadRequest(new { message = result.Message });
    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
