using Fastasys.ApiService.Data;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.OrganizerAreas.Catalog;

[ApiController]
[Route("api/organizer-areas")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
public class OrganizerAreasController(FastasysDbContext db, IOptions<ConventionOptions> convention, IOrganizerAreaCatalog catalog) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        await CurrentYear(ct) is int year ? Ok(await catalog.ListAsync(year, ct)) : Conflict();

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
        return (await catalog.RemoveAsync(id, input, ct)) switch
        {
            AreaCatalogStatus.Removed => NoContent(),
            AreaCatalogStatus.NotFound => NotFound(),
            _ => Conflict(),
        };
    }

    private async Task<IActionResult> Save(int? id, OrganizerAreaInput input, CancellationToken ct)
    {
        if (await CurrentYear(ct) != input.Year) return Conflict();
        var result = await catalog.SaveAsync(id, input, ct);
        return result.Status switch
        {
            AreaCatalogStatus.Created => StatusCode(StatusCodes.Status201Created, result.Area),
            AreaCatalogStatus.Updated => Ok(result.Area),
            AreaCatalogStatus.NotFound => NotFound(),
            _ => BadRequest(),
        };
    }

    private async Task<int?> CurrentYear(CancellationToken ct) => (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;

}
