using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.HeroForce.Shifts;

public record HeroForceCategoryDto(int Id, string Name, string Description, string ColorHex);

public record HeroForceShiftDto(
    int Id,
    int CategoryId,
    string CategoryName,
    string Title,
    string Description,
    DateTime StartTime,
    DateTime EndTime,
    int MaxParticipants,
    int CurrentParticipants
);

public record CreateHeroForceShiftDto(
    int CategoryId,
    string Title,
    string Description,
    DateTime StartTime,
    DateTime EndTime,
    int MaxParticipants,
    string? MeetingPlace = null
);

[ApiController]
[Route("api/hero-force")]
[Authorize(Policy = "HeroForceView")]
public class HeroForceController(FastasysDbContext db) : ControllerBase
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
        if (!HeroShiftTiming.IsValid(dto.StartTime, dto.EndTime) || dto.MaxParticipants is < 1 or > 200 || dto.MeetingPlace?.Length > 120)
            return BadRequest();
        var category = await db.HeroForceCategories.FindAsync(dto.CategoryId);
        if (category == null)
            return BadRequest("Invalid category ID");

        var shift = new HeroForceShift
        {
            CategoryId = dto.CategoryId,
            Title = dto.Title,
            Description = dto.Description,
            StartTime = dto.StartTime,
            EndTime = dto.EndTime,
            MaxParticipants = dto.MaxParticipants,
            UsesTaskStart = true,
            MeetingPlace = dto.MeetingPlace?.Trim() ?? string.Empty,
        };

        db.HeroForceShifts.Add(shift);
        await db.SaveChangesAsync();

        return Ok(
            new HeroForceShiftDto(
                shift.Id,
                shift.CategoryId,
                category.Name,
                shift.Title,
                shift.Description,
                shift.StartTime,
                shift.EndTime,
                shift.MaxParticipants,
                0
            )
        );
    }
}
