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

public record OrganizerAreaContactInput(int? UserId, [StringLength(150)] string? Name);

public record OrganizerAreaYearInput(
    [Required, MaxLength(25)] OrganizerAreaContactInput[] HagContacts,
    [Required, MaxLength(25)] OrganizerAreaContactInput[] AreaLeads,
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
        var assignments = await db.OrganizerAreaYears.AsNoTracking().Include(row => row.Contacts).Where(row => row.Year == year)
            .ToDictionaryAsync(row => row.AreaId, ct);
        return Ok(areas.Select(area => new { area, assignment = assignments.TryGetValue(area.Id, out var assignment) ? Map(assignment) : null }));
    }

    [HttpGet("people")]
    public async Task<IActionResult> People(CancellationToken ct) =>
        Ok(await db.Users.AsNoTracking().Where(u => u.IsActive)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName).ThenBy(u => u.Username)
            .Select(u => new { u.Id, u.Username, Name = (u.FirstName + " " + u.LastName).Trim() })
            .Select(u => new { u.Id, Name = u.Name == "" ? u.Username : u.Name })
            .ToListAsync(ct));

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

        if (input.HagContacts.Any(contact => contact is null) || input.AreaLeads.Any(contact => contact is null))
            return BadRequest();

        var assignment = await db.OrganizerAreaYears.Include(row => row.Contacts)
            .SingleOrDefaultAsync(row => row.AreaId == id && row.Year == year, ct);
        var ids = input.HagContacts.Concat(input.AreaLeads).Select(contact => contact.UserId).OfType<int>().Distinct().ToArray();
        var existingIds = assignment?.Contacts.Select(contact => contact.UserId).OfType<int>().ToArray() ?? [];
        var users = await db.Users.Where(user => ids.Contains(user.Id) && (user.IsActive || existingIds.Contains(user.Id)))
            .ToDictionaryAsync(user => user.Id, user => user, ct);
        if (users.Count != ids.Length)
            return BadRequest(new { message = "Only active Fastasys users can be newly assigned." });

        if (assignment is null)
        {
            assignment = new OrganizerAreaYear { AreaId = id, Year = year };
            db.OrganizerAreaYears.Add(assignment);
        }

        foreach (var contact in assignment.Contacts.ToArray())
            assignment.Contacts.Remove(contact);

        AddContacts(input.HagContacts, true);
        AddContacts(input.AreaLeads, false);
        assignment.Notes = Clean(input.Notes);
        assignment.BudgetSubmitted = input.BudgetSubmitted;
        await db.SaveChangesAsync(ct);
        return Ok(Map(assignment));

        void AddContacts(OrganizerAreaContactInput[] contacts, bool isHagContact)
        {
            foreach (var contact in contacts.DistinctBy(contact => contact.UserId is int userId
                ? $"user:{userId}" : $"name:{Clean(contact.Name)?.ToUpperInvariant()}"))
            {
                var name = Clean(contact.Name);
                if (contact.UserId is int userId)
                {
                    var user = users[userId];
                    name = Clean($"{user.FirstName} {user.LastName}") ?? user.Username;
                }
                if (name is null) continue;
                assignment.Contacts.Add(new OrganizerAreaAssignment { UserId = contact.UserId, Name = name, IsHagContact = isHagContact });
            }
        }
    }

    private static OrganizerAreaYearInput Map(OrganizerAreaYear assignment) =>
        new(
            assignment.Contacts.Where(contact => contact.IsHagContact).OrderBy(contact => contact.Id)
                .Select(contact => new OrganizerAreaContactInput(contact.UserId, contact.Name)).ToArray(),
            assignment.Contacts.Where(contact => !contact.IsHagContact).OrderBy(contact => contact.Id)
                .Select(contact => new OrganizerAreaContactInput(contact.UserId, contact.Name)).ToArray(),
            assignment.Notes,
            assignment.BudgetSubmitted
        );

    private static void Copy(OrganizerArea area, OrganizerAreaInput input)
    {
        area.NameDanish = input.NameDanish.Trim();
        area.NameEnglish = Clean(input.NameEnglish);
        area.Subcategory = Clean(input.Subcategory);
        area.AreaEmail = Clean(input.AreaEmail);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
