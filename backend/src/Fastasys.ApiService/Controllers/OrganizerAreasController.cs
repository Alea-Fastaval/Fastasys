using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

public record OrganizerAreaContactInput(int? UserId, [StringLength(150)] string? Name);

public record OrganizerAreaInput(
    [Required, StringLength(150)] string NameDanish,
    [StringLength(150)] string? NameEnglish,
    [StringLength(150)] string? Subcategory,
    [StringLength(254), EmailAddress] string? AreaEmail,
    [Required, MaxLength(25)] OrganizerAreaContactInput[] HagContacts,
    [Required, MaxLength(25)] OrganizerAreaContactInput[] AreaLeads,
    [StringLength(4000)] string? Notes,
    [Range(2000, 2100)] int Year,
    [MaxLength(25)] int[]? OrganizerUserIds = null
);

[ApiController]
[Route("api/organizer-areas")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
public class OrganizerAreasController(FastasysDbContext db, IOptions<ConventionOptions> convention) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (await CurrentYear(ct) is not int year) return Conflict();
        var areas = await db.OrganizerAreas.AsNoTracking().Where(row => !row.IsArchived).OrderBy(row => row.NameDanish).ToListAsync(ct);
        var assignments = await db.OrganizerAreaYears.AsNoTracking().Include(row => row.Contacts).Where(row => row.Year == year)
            .ToDictionaryAsync(row => row.AreaId, ct);
        var budgetStates = await db.FestivalBudgets.AsNoTracking().Where(row => row.Year == year && row.AreaId != null)
            .Select(row => new { row.ScopeId, row.Stage, row.ApprovedRevision }).ToDictionaryAsync(row => row.ScopeId, ct);
        var areasWithBudgets = await db.FestivalBudgets.AsNoTracking().Where(row => row.AreaId != null).Select(row => row.ScopeId)
            .Distinct().ToListAsync(ct);
        var areasWithParticipants = await db.Participants.AsNoTracking().Where(row => row.OrganizerAreaId.HasValue)
            .Select(row => row.OrganizerAreaId!.Value).Distinct().ToListAsync(ct);
        var areasWithAssignments = await db.OrganizerAreaYears.AsNoTracking()
            .Where(row => row.Contacts.Any() || row.Notes != null).Select(row => row.AreaId).Distinct().ToListAsync(ct);
        return Ok(new
        {
            year,
            rows = areas.Select(area =>
        {
            var budget = budgetStates.GetValueOrDefault(area.Id);
            return new
            {
                area,
                assignment = assignments.TryGetValue(area.Id, out var assignment) ? Map(assignment) : null,
                budgetStage = budget?.Stage ?? "empty",
                approvedRevision = budget?.ApprovedRevision ?? 0,
                canRemove = !IsSystemArea(area.Id) && !areasWithBudgets.Contains(area.Id)
                    && !areasWithParticipants.Contains(area.Id) && !areasWithAssignments.Contains(area.Id),
            };
        })
        });
    }

    [HttpGet("people")]
    public async Task<IActionResult> People(CancellationToken ct) =>
        Ok(await db.Users.AsNoTracking().Where(u => u.IsActive)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName).ThenBy(u => u.Username)
            .Select(u => new { u.Id, u.Username, Name = (u.FirstName + " " + u.LastName).Trim() })
            .Select(u => new { u.Id, Name = u.Name == "" ? u.Username : u.Name })
            .ToListAsync(ct));

    [HttpPost]
    public Task<IActionResult> Create(OrganizerAreaInput input, CancellationToken ct) => Save(null, input, ct);

    [HttpPut("{id:int}")]
    public Task<IActionResult> Update(int id, OrganizerAreaInput input, CancellationToken ct) => Save(id, input, ct);

    [HttpPost("{id:int}/remove")]
    public async Task<IActionResult> Remove(int id, RemoveOrganizerAreaInput input, CancellationToken ct)
    {
        if (await CurrentYear(ct) != input.Year) return Conflict();
        var area = await db.OrganizerAreas.FindAsync([id], ct);
        if (area is null || area.IsArchived) return NotFound();
        if (input.Confirmation != area.NameDanish || IsSystemArea(id)
            || await db.FestivalBudgets.AnyAsync(row => row.ScopeId == id, ct)
            || await db.Participants.AnyAsync(row => row.OrganizerAreaId == id, ct)
            || await db.OrganizerAreaYears.AnyAsync(row => row.AreaId == id && (row.Contacts.Any() || row.Notes != null), ct))
            return Conflict();
        area.IsArchived = true;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<IActionResult> Save(int? id, OrganizerAreaInput input, CancellationToken ct)
    {
        if (await CurrentYear(ct) != input.Year) return Conflict();
        if (input.HagContacts.Any(contact => contact is null) || input.AreaLeads.Any(contact => contact is null))
            return BadRequest();
        var area = id is int existingId ? await db.OrganizerAreas.FindAsync([existingId], ct) : new OrganizerArea();
        if (area is null || area.IsArchived) return NotFound();

        var assignment = id is int areaId
            ? await db.OrganizerAreaYears.Include(row => row.Contacts)
                .SingleOrDefaultAsync(row => row.AreaId == areaId && row.Year == input.Year, ct)
            : null;
        var organizerIds = input.OrganizerUserIds?.Distinct().ToArray();
        if (organizerIds?.Any(userId => userId <= 0) == true) return BadRequest();
        var ids = input.HagContacts.Concat(input.AreaLeads).Select(contact => contact.UserId).OfType<int>()
            .Concat(organizerIds ?? []).Distinct().ToArray();
        var existingIds = assignment?.Contacts.Select(contact => contact.UserId).OfType<int>().ToArray() ?? [];
        var users = await db.Users.Where(user => ids.Contains(user.Id) && (user.IsActive || existingIds.Contains(user.Id)))
            .ToDictionaryAsync(user => user.Id, user => user, ct);
        if (users.Count != ids.Length) return BadRequest();

        if (assignment is null)
        {
            assignment = new OrganizerAreaYear { Area = area, Year = input.Year };
            db.OrganizerAreaYears.Add(assignment);
        }
        foreach (var contact in assignment.Contacts.Where(contact => !contact.IsOrganizer || organizerIds is not null).ToArray())
            assignment.Contacts.Remove(contact);
        AddContacts(input.HagContacts, true);
        AddContacts(input.AreaLeads, false);
        if (organizerIds is not null)
        {
            foreach (var userId in organizerIds)
            {
                var user = users[userId];
                assignment.Contacts.Add(new OrganizerAreaAssignment
                {
                    UserId = userId,
                    Name = Clean($"{user.FirstName} {user.LastName}") ?? user.Username,
                    IsOrganizer = true,
                });
            }
        }
        assignment.Notes = Clean(input.Notes);
        area.NameDanish = input.NameDanish.Trim();
        area.NameEnglish = Clean(input.NameEnglish);
        area.Subcategory = Clean(input.Subcategory);
        area.AreaEmail = Clean(input.AreaEmail);
        await db.SaveChangesAsync(ct);
        return id is null ? StatusCode(StatusCodes.Status201Created, area) : Ok(area);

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

    private async Task<int?> CurrentYear(CancellationToken ct) => (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;

    private static bool IsSystemArea(int id) => id is OrganizerArea.ScenarioAuthorId or OrganizerArea.BoardGameDesignerId;

    private static object Map(OrganizerAreaYear assignment) => new
    {
        hagContacts = assignment.Contacts.Where(contact => contact.IsHagContact).OrderBy(contact => contact.Id)
            .Select(contact => new OrganizerAreaContactInput(contact.UserId, contact.Name)).ToArray(),
        areaLeads = assignment.Contacts.Where(contact => !contact.IsHagContact && !contact.IsOrganizer).OrderBy(contact => contact.Id)
            .Select(contact => new OrganizerAreaContactInput(contact.UserId, contact.Name)).ToArray(),
        organizers = assignment.Contacts.Where(contact => contact.IsOrganizer && contact.UserId.HasValue)
            .OrderBy(contact => contact.Id).Select(contact => new OrganizerAreaContactInput(contact.UserId, contact.Name)).ToArray(),
        assignment.Notes,
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public record RemoveOrganizerAreaInput([Required, StringLength(150)] string Confirmation, [Range(2000, 2100)] int Year);
