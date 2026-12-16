using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.Controllers;

public record BudgetLine(
    Guid Id,
    [Required, StringLength(120)] string Post,
    [Required, StringLength(160)] string Title,
    [RegularExpression("^(income|expense)$")] string Kind,
    [Range(1, 100000)] int Quantity,
    decimal UnitPrice,
    [RegularExpression("^(required|optional)$")] string Priority,
    [StringLength(1000)] string? Note
);

public record BudgetCommand(
    Guid? Stamp,
    [Required, RegularExpression("^(save|submit|withdraw|return|approve|revise|correct)$")] string Action,
    [MaxLength(500)] BudgetLine[]? Lines,
    [StringLength(1000)] string? Note
);

[ApiController]
[Authorize]
[Route("api/economy/budgets/{year:int}")]
public class FestivalBudgetController(FastasysDbContext db, IOptions<ConventionOptions> convention) : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [HttpGet]
    [HttpGet("~/api/users/{previewUserId:int}/access-preview/budgets/{year:int}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> List(
        [Range(2000, 2100)] int year,
        CancellationToken ct,
        [FromRoute] int? previewUserId = null
    )
    {
        var access = await Access(year, ct, previewUserId);
        if (access is null) return Forbid();
        var areas = await db.OrganizerAreas.AsNoTracking()
            .Where(area => access.ReadAll || access.Areas.Contains(area.Id))
            .OrderBy(area => area.NameDanish)
            .Select(area => new { area.Id, area.NameDanish, area.NameEnglish, area.Subcategory, area.IsArchived })
            .ToListAsync(ct);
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
    [HttpGet("~/api/users/{previewUserId:int}/access-preview/budgets/{year:int}/{scopeId:int}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Get(
        [Range(2000, 2100)] int year,
        [Range(0, int.MaxValue)] int scopeId,
        CancellationToken ct,
        [FromRoute] int? previewUserId = null
    )
    {
        var access = await Access(year, ct, previewUserId);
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

        switch (command.Action)
        {
            case "save" or "submit" when plan.Stage == "draft":
                if (!TryNormalize(command.Lines, out lines)) return BadRequest();
                if (command.Action == "submit" && lines.Length == 0 && plan.ApprovedRevision == 0) return BadRequest();
                plan.WorkingLines = Pack(lines);
                if (command.Action == "submit") plan.Stage = "submitted";
                break;
            case "withdraw" when plan.Stage == "submitted":
                plan.Stage = "draft";
                break;
            case "return" when plan.Stage == "submitted" && note is not null:
                plan.Stage = "draft";
                break;
            case "approve" when plan.Stage == "submitted":
                plan.Stage = "approved";
                plan.ApprovedRevision++;
                break;
            case "revise" when plan.Stage == "approved":
                plan.Stage = "draft";
                break;
            case "correct" when plan.Stage == "approved" && note is not null:
                if (!TryNormalize(command.Lines, out lines)) return BadRequest();
                plan.WorkingLines = Pack(lines);
                plan.ApprovedRevision++;
                break;
            default:
                return Conflict();
        }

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

    private Task<Scope?> GetScope(int scopeId, CancellationToken ct) => scopeId == 0
        ? Task.FromResult<Scope?>(new Scope(0, "Fælles poster", "Shared entries", null, false))
        : db.OrganizerAreas.AsNoTracking().Where(area => area.Id == scopeId)
            .Select(area => new Scope(area.Id, area.NameDanish, area.NameEnglish, area.Subcategory, area.IsArchived)).SingleOrDefaultAsync(ct);

    private async Task<BudgetAccess?> Access(int year, CancellationToken ct, int? previewUserId = null)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        if (previewUserId is int targetId)
        {
            if (!User.IsInRole(RequireActiveAdminFilter.Role) ||
                !await RequireActiveAdminFilter.IsActiveAdminAsync(db, id, ct))
                return null;

            HttpContext.RequestServices.GetRequiredService<ILogger<FestivalBudgetController>>().LogInformation(
                "Budget access preview requested by admin {ActorUserId} for user {TargetUserId}, year {FestivalYear}",
                id,
                targetId,
                year
            );
            id = targetId;
        }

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
            ? await db.Set<OrganizerAreaAssignment>().AsNoTracking()
                .Where(row => row.Year == year && row.UserId == id && !row.IsHagContact &&
                    (row.IsOrganizer ? mayView : mayEdit))
                .Select(row => new { row.AreaId, row.IsOrganizer }).Distinct().ToArrayAsync(ct)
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

    internal static BudgetLine[] Approved(FestivalBudget? plan) =>
        Parse(plan?.Revisions.SingleOrDefault(row => row.Version == plan.ApprovedRevision && row.Action is "approve" or "correct")?.Lines);

    private static BudgetTotals Totals(BudgetLine[] lines)
    {
        var income = lines.Where(row => row.Kind == "income").Sum(row => row.Quantity * row.UnitPrice);
        var expense = lines.Where(row => row.Kind == "expense").Sum(row => row.Quantity * row.UnitPrice);
        return new BudgetTotals(income, expense, income - expense);
    }

    private static PostSummary[] SummarizePosts(BudgetLine[] approved, BudgetLine[] working, IEnumerable<(string Post, decimal Amount)>? actual = null)
    {
        // Display grouping within a single scope and year, not a financial or cross-year identity.
        var comparer = StringComparer.OrdinalIgnoreCase;
        var approvedPosts = approved.GroupBy(line => line.Post, comparer).ToDictionary(group => group.Key, group => Totals(group.ToArray()), comparer);
        var workingPosts = working.GroupBy(line => line.Post, comparer).ToDictionary(group => group.Key, group => Totals(group.ToArray()), comparer);
        var bookedPosts = (actual ?? []).GroupBy(item => item.Post, comparer)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount), comparer);
        return approvedPosts.Keys.Concat(workingPosts.Keys).Concat(bookedPosts.Keys).Distinct(comparer)
            .Order(StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("da-DK"), true))
            .Select(name => new PostSummary(name, approvedPosts.GetValueOrDefault(name), workingPosts.GetValueOrDefault(name), bookedPosts.GetValueOrDefault(name)))
            .ToArray();
    }

    private sealed record BudgetTotals(decimal Income, decimal Expense, decimal Net);
    private sealed record PostSummary(string Name, BudgetTotals? Approved, BudgetTotals? Proposed, decimal BookedExpense);

    private static bool TryNormalize(BudgetLine[]? input, out BudgetLine[] lines)
    {
        lines = [];
        if (input is null || input.Length > 500 || input.Any(line => line is null
            || line.Id == Guid.Empty || string.IsNullOrWhiteSpace(line.Post) || string.IsNullOrWhiteSpace(line.Title)
            || line.Kind is not ("income" or "expense") || line.Priority is not ("required" or "optional")
            || line.Quantity is < 1 or > 100000 || line.UnitPrice is < 0 or > 10000000 || decimal.Round(line.UnitPrice, 2) != line.UnitPrice || line.UnitPrice * line.Quantity > 1000000000)
            || input.Select(row => row.Id).Distinct().Count() != input.Length) return false;
        lines = input.Select(row => row with { Post = row.Post.Trim(), Title = row.Title.Trim(), Note = Clean(row.Note) }).ToArray();
        return true;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static BudgetLine[] Parse(string? json) => json is null ? [] : JsonSerializer.Deserialize<BudgetLine[]>(json, Json) ?? [];
    private static string Pack(BudgetLine[] lines) => JsonSerializer.Serialize(lines, Json);
    private sealed record Scope(int Id, string NameDanish, string? NameEnglish, string? Subcategory, bool Archived);
    private sealed record BudgetAccess(int ActorId, bool Review, bool ReadAll, int[] Areas, int[] EditableAreas)
    {
        public bool CanRead(int scopeId) => ReadAll || Areas.Contains(scopeId);
        public bool CanDraft(int scopeId) => Review || EditableAreas.Contains(scopeId);
    }
}
