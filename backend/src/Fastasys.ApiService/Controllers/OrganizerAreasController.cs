using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

public record OrganizerAreaInput(
    [Required, StringLength(150)] string NameDanish,
    [StringLength(150)] string? NameEnglish,
    [StringLength(150)] string? Subcategory,
    [StringLength(254), EmailAddress] string? AreaEmail
);

public record OrganizerAreaYearInput(
    int? HagUserId,
    int? LeadUserId,
    [StringLength(150)] string? HagName,
    [StringLength(150)] string? LeadName,
    [StringLength(4000)] string? Notes,
    bool BudgetSubmitted
);

[ApiController]
[Route("api/organizer-areas")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
public class OrganizerAreasController(InfosysDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery, Range(2000, 2100)] int year, CancellationToken ct)
    {
        var areas = await db.OrganizerAreas.AsNoTracking().OrderBy(row => row.NameDanish).ToListAsync(ct);
        var assignments = await db.OrganizerAreaYears.AsNoTracking().Where(row => row.Year == year)
            .ToDictionaryAsync(row => row.AreaId, ct);
        return Ok(areas.Select(area => new { area, assignment = assignments.GetValueOrDefault(area.Id) }));
    }

    [HttpGet("people")]
    public async Task<IActionResult> People(CancellationToken ct) =>
        Ok(await db.Users.AsNoTracking().Where(u => u.IsActive)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName).ThenBy(u => u.Username)
            .Select(u => new { u.Id, Name = (u.FirstName + " " + u.LastName).Trim() == ""
                ? u.Username : (u.FirstName + " " + u.LastName).Trim() }).ToListAsync(ct));

    [HttpPost]
    public async Task<IActionResult> Create(OrganizerAreaInput input, CancellationToken ct)
    {
        var area = new OrganizerArea();
        Copy(area, input);
        db.OrganizerAreas.Add(area);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, area);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, OrganizerAreaInput input, CancellationToken ct)
    {
        var area = await db.OrganizerAreas.FindAsync([id], ct);
        if (area is null) return NotFound();
        Copy(area, input);
        await db.SaveChangesAsync(ct);
        return Ok(area);
    }

    [HttpPut("{id:int}/archive")]
    public async Task<IActionResult> Archive(int id, [FromQuery] bool archived, CancellationToken ct)
    {
        var area = await db.OrganizerAreas.FindAsync([id], ct);
        if (area is null) return NotFound();
        if (archived && id is OrganizerArea.ScenarioAuthorId or OrganizerArea.BoardGameDesignerId)
            return Conflict();
        area.IsArchived = archived;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("{id:int}/years/{year:int}")]
    public async Task<IActionResult> UpdateYear(int id, [Range(2000, 2100)] int year, OrganizerAreaYearInput input, CancellationToken ct)
    {
        var area = await db.OrganizerAreas.FindAsync([id], ct);
        if (area is null) return NotFound();
        if (area.IsArchived) return Conflict();

        var assignment = await db.OrganizerAreaYears.FindAsync([id, year], ct);
        var ids = new[] { input.HagUserId, input.LeadUserId }.OfType<int>().Distinct().ToArray();
        if (await db.Users.CountAsync(u => ids.Contains(u.Id) && u.IsActive, ct) != ids.Length)
            return BadRequest(new { message = "Only active Fastasys users can be assigned." });

        if (assignment is null)
        {
            assignment = new OrganizerAreaYear { AreaId = id, Year = year };
            db.OrganizerAreaYears.Add(assignment);
        }

        assignment.HagUserId = input.HagUserId;
        assignment.LeadUserId = input.LeadUserId;
        assignment.HagName = Clean(input.HagName);
        assignment.LeadName = Clean(input.LeadName);
        assignment.Notes = Clean(input.Notes);
        assignment.BudgetSubmitted = input.BudgetSubmitted;
        await db.SaveChangesAsync(ct);
        return Ok(assignment);
    }

    private static void Copy(OrganizerArea area, OrganizerAreaInput input)
    {
        area.NameDanish = input.NameDanish.Trim();
        area.NameEnglish = Clean(input.NameEnglish);
        area.Subcategory = Clean(input.Subcategory);
        area.AreaEmail = Clean(input.AreaEmail);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
