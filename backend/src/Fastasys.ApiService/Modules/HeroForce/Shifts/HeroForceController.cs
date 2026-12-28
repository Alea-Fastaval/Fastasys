using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.HeroForce.Shifts;

[ApiController]
[Route("api/hero-force")]
[Authorize(Policy = "HeroForceView")]
public class HeroForceController(FastasysDbContext db, IHeroShiftOperations shifts) : ControllerBase
{
    [HttpGet("categories")]
    public async Task<ActionResult<IEnumerable<HeroForceCategoryDto>>> GetCategories()
    {
        var categories = await db
            .HeroForceCategories.AsNoTracking()
            .Select(c => new HeroForceCategoryDto(c.Id, c.Name, c.Description, c.ColorHex))
            .ToListAsync();

        return Ok(categories);
    }

    [HttpGet("shifts")]
    public async Task<ActionResult<IEnumerable<HeroForceShiftDto>>> GetShifts([FromQuery] int? categoryId)
    {
        var query = db
            .HeroForceShifts.AsNoTracking()
            .Include(s => s.Category)
            .Include(s => s.Participants)
            .AsQueryable();

        if (categoryId.HasValue)
        {
            query = query.Where(s => s.CategoryId == categoryId.Value);
        }

        var list = await query
            .Select(s => new HeroForceShiftDto(
                s.Id,
                s.CategoryId,
                s.Category.Name,
                s.Title,
                s.Description,
                s.StartTime,
                s.EndTime,
                s.MaxParticipants,
                s.Participants.Count
            ))
            .ToListAsync();

        return Ok(list);
    }

    [HttpPost("shifts")]
    [Authorize(Policy = "HeroForceEdit")]
    public async Task<ActionResult<HeroForceShiftDto>> CreateShift([FromBody] CreateHeroForceShiftDto dto)
    {
        var result = await shifts.CreateLegacyAsync(dto);
        return result.Status == HeroShiftWriteStatus.Saved ? Ok(result.Value)
            : result.Error is null ? BadRequest() : BadRequest(result.Error);
    }
}
