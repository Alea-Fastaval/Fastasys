using Fastasys.ApiService.Modules.Finance.Domain;
using static Fastasys.ApiService.Modules.Finance.Domain.BudgetRules;
using static Fastasys.ApiService.Modules.Finance.Budgets.BudgetSnapshots;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.Modules.Finance.Budgets;

public record BudgetCommand(
    Guid? Stamp,
    [Required, RegularExpression("^(save|submit|withdraw|return|approve|revise|correct)$")] string Action,
    [MaxLength(500)] BudgetLine[]? Lines,
    [StringLength(1000)] string? Note
);

[ApiController]
[Authorize]
[Route("api/economy/budgets/{year:int}")]
public class FestivalBudgetController(FastasysDbContext db, IOptions<ConventionOptions> convention, IOrganizerAreaFacts areaFacts) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([Range(2000, 2100)] int year, CancellationToken ct)
    {
        var access = await Access(year, ct);
        if (access is null) return Forbid();
        var areas = await areaFacts.ReadAsync(access.ReadAll ? null : access.Areas, ct);
        var visible = areas.Select(area => area.Id).Append(access.ReadAll ? 0 : -1).ToArray();
        var plans = await db.FestivalBudgets.AsNoTracking().Where(plan => plan.Year == year && visible.Contains(plan.ScopeId))
            .Include(plan => plan.Revisions.Where(revision => revision.Action == "approve" || revision.Action == "correct"))
            .ToDictionaryAsync(plan => plan.ScopeId, ct);
        var booked = await db.FestivalReceiptAllocations.AsNoTracking()
            .Where(item => visible.Contains(item.ScopeId) && item.Receipt.Year == year &&
                item.Receipt.PostedAtUtc.HasValue && !item.Receipt.VoidedAtUtc.HasValue)
            .GroupBy(item => new { item.ScopeId, item.BudgetLineId, item.Post })
            .Select(group => new { group.Key.ScopeId, group.Key.BudgetLineId, group.Key.Post, Amount = group.Sum(item => item.Amount) }).ToListAsync(ct);
        var scopes = areas.Where(area => !area.IsArchived || plans.ContainsKey(area.Id)).Select(area =>
            new Scope(area.Id, area.NameDanish, area.NameEnglish, area.Subcategory, area.IsArchived)).ToList();
        if (access.ReadAll) scopes.Insert(0, new Scope(0, "Fælles poster", "Shared entries", null, false));
        return Ok(scopes.Select(scope =>
        {
            var plan = plans.GetValueOrDefault(scope.Id);
            var approved = Approved(plan);
            var currentNames = approved.ToDictionary(line => line.Id, line => line.Post);
            return new
            {
                scope,
                stage = plan?.Stage ?? "empty",
                version = plan?.ApprovedRevision ?? 0,
                canDraft = !scope.Archived && access.CanDraft(scope.Id),
                posts = SummarizePosts(approved, Parse(plan?.WorkingLines),
                    booked.Where(item => item.ScopeId == scope.Id)
                        .Select(item => (currentNames.GetValueOrDefault(item.BudgetLineId) ?? item.Post, item.Amount))),
            };
        }));
    }

    [HttpGet("{scopeId:int}")]
    public async Task<IActionResult> Get([Range(2000, 2100)] int year, [Range(0, int.MaxValue)] int scopeId, CancellationToken ct)
    {
        var access = await Access(year, ct);
        if (access is null || !access.CanRead(scopeId)) return Forbid();
        var scope = await GetScope(scopeId, ct);
        if (scope is null) return NotFound();
        var plan = await Find(year, scopeId, ct);
        return Ok(Detail(plan, scope, access));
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

        var plan = await Find(year, scopeId, ct);
        if (plan?.Stamp != command.Stamp) return Conflict();
        var isNew = plan is null;
        plan ??= new FestivalBudget { Year = year, ScopeId = scopeId, AreaId = scopeId == 0 ? null : scopeId };
        var note = Clean(command.Note);
        var lines = Parse(plan.WorkingLines);

        var transition = ChangeStage(plan.Stage, plan.ApprovedRevision, command.Action, note, command.Lines, lines);
        if (transition.Outcome == BudgetChangeOutcome.Invalid) return BadRequest();
        if (transition.Outcome == BudgetChangeOutcome.Conflict) return Conflict();
        plan.Stage = transition.Stage;
        plan.ApprovedRevision = transition.ApprovedRevision;
        lines = transition.Lines;
        if (transition.ReplaceLines) plan.WorkingLines = Pack(lines);

        if (command.Action != "save")
        {
            plan.Revisions.Add(new FestivalBudgetRevision
            {
                Number = plan.Revisions.Select(row => row.Number).DefaultIfEmpty().Max() + 1,
                Version = plan.ApprovedRevision + (plan.Stage == "approved" ? 0 : 1),
                ActorId = access.ActorId,
                AtUtc = DateTime.UtcNow,
                Action = command.Action,
                Lines = Pack(lines),
                Note = note,
            });
        }
        plan.Stamp = Guid.NewGuid();
        if (isNew) db.FestivalBudgets.Add(plan);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict();
        }
        return Ok(Detail(plan, scope, access));
    }

    private Task<FestivalBudget?> Find(int year, int scopeId, CancellationToken ct) =>
        db.FestivalBudgets.Include(plan => plan.Revisions).SingleOrDefaultAsync(plan => plan.Year == year && plan.ScopeId == scopeId, ct);

    private async Task<Scope?> GetScope(int scopeId, CancellationToken ct)
    {
        if (scopeId == 0) return new Scope(0, "Fælles poster", "Shared entries", null, false);
        var area = await areaFacts.FindAsync(scopeId, ct);
        return area is null ? null : new Scope(area.Id, area.NameDanish, area.NameEnglish, area.Subcategory, area.IsArchived);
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

    private static object Detail(FestivalBudget? plan, Scope scope, BudgetAccess access)
    {
        var approved = Approved(plan);
        var working = Parse(plan?.WorkingLines);
        return new
        {
            scope,
            stamp = plan?.Stamp,
            stage = plan?.Stage ?? "draft",
            version = plan?.ApprovedRevision ?? 0,
            canDraft = !scope.Archived && access.CanDraft(scope.Id),
            canReview = !scope.Archived && access.Review,
            lines = working,
            approvedLines = approved,
            proposed = Totals(working),
            approved = Totals(approved),
            posts = SummarizePosts(approved, working),
            history = plan?.Revisions.OrderByDescending(row => row.Number)
                .Select(row => new { row.Number, row.Version, row.Action, row.ActorId, row.AtUtc, row.Note, totals = Totals(Parse(row.Lines)) })
                .ToArray(),
        };
    }

    private sealed record Scope(int Id, string NameDanish, string? NameEnglish, string? Subcategory, bool Archived);
    private sealed record BudgetAccess(int ActorId, bool Review, bool ReadAll, int[] Areas, int[] EditableAreas)
    {
        public bool CanRead(int scopeId) => ReadAll || Areas.Contains(scopeId);
        public bool CanDraft(int scopeId) => Review || EditableAreas.Contains(scopeId);
    }
}
