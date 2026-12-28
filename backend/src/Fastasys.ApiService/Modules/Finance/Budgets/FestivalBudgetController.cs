using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Finance.Budgets;

[ApiController]
[Authorize]
[Route("api/economy/budgets/{year:int}")]
public class FestivalBudgetController(FastasysDbContext db, IOptions<ConventionOptions> convention, IOrganizerAreaFacts areaFacts, IFinanceBudgets budgets) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([Range(2000, 2100)] int year, CancellationToken ct)
    {
        var access = await Access(year, ct);
        if (access is null) return Forbid();
        var areas = await areaFacts.ReadAsync(access.ReadAll ? null : access.Areas, ct);
        return Ok(await budgets.ListAsync(year, areas.Select(area => new BudgetScope(area.Id, area.NameDanish, area.NameEnglish, area.Subcategory, area.IsArchived)).ToArray(), access, ct));
    }

    [HttpGet("{scopeId:int}")]
    public async Task<IActionResult> Get([Range(2000, 2100)] int year, [Range(0, int.MaxValue)] int scopeId, CancellationToken ct)
    {
        var access = await Access(year, ct);
        if (access is null || !access.CanRead(scopeId)) return Forbid();
        var scope = await GetScope(scopeId, ct);
        if (scope is null) return NotFound();
        return Ok(await budgets.GetAsync(year, scope, access, ct));
    }

    [HttpPut("{scopeId:int}")]
    public async Task<IActionResult> Change(
        [Range(2000, 2100)] int year,
        [Range(0, int.MaxValue)] int scopeId,
        BudgetCommand command,
        CancellationToken ct
    )
    {
        var access = await Access(year, ct);
        if (access is null || !access.CanRead(scopeId)) return Forbid();
        var review = command.Action is "return" or "approve" or "correct";
        if (review ? !access.Review : !access.CanDraft(scopeId)) return Forbid();
        var activeYear = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        if (year != activeYear) return Conflict(new { reason = "inactiveFestivalYear" });
        var scope = await GetScope(scopeId, ct);
        if (scope is null) return NotFound();
        if (scope.Archived) return Conflict();

        var result = await budgets.ChangeAsync(year, scope, access, command, ct);
        return result.Status switch
        {
            FinanceStatus.Ok => Ok(result.Value),
            FinanceStatus.Invalid => BadRequest(),
            _ => Conflict(),
        };
    }

    private async Task<BudgetScope?> GetScope(int scopeId, CancellationToken ct)
    {
        if (scopeId == 0) return new BudgetScope(0, "Fælles poster", "Shared entries", null, false);
        var area = await areaFacts.FindAsync(scopeId, ct);
        return area is null ? null : new BudgetScope(area.Id, area.NameDanish, area.NameEnglish, area.Subcategory, area.IsArchived);
    }

    private async Task<BudgetAccess?> Access(int year, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        var actor = await db.Users.AsNoTracking().Where(user => user.Id == id && user.IsActive)
            .Select(user => new
            {
                Admin = user.UserRoles.Any(role => role.Role.Name == "Admin"),
                Rights = user.UserRoles.SelectMany(role => role.Role.RolePrivileges.Select(grant => grant.Privilege.Key)).ToList(),
            }).SingleOrDefaultAsync(ct);
        if (actor is null) return null;
        var review = actor.Admin || actor.Rights.Contains("budget_approve");
        var readAll = review || actor.Rights.Contains("accounting_view") || actor.Rights.Contains("accounting_edit");
        var mayEdit = actor.Rights.Contains("budget_area_edit");
        var mayView = actor.Rights.Contains("budget_area_view");
        var assignments = (mayEdit || mayView)
            ? (await areaFacts.ReadMembershipsAsync(id, year, ct)).Where(row => row.IsOrganizer ? mayView : mayEdit).ToArray()
            : [];
        var areas = assignments.Select(row => row.AreaId).Distinct().ToArray();
        var editableAreas = assignments.Where(row => !row.IsOrganizer).Select(row => row.AreaId).ToArray();
        return readAll || mayEdit || mayView ? new(id, review, readAll, areas, editableAreas) : null;
    }
}
