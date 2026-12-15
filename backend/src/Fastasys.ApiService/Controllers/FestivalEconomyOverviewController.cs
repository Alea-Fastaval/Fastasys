using System.Data;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/economy/overview")]
public sealed class FestivalEconomyOverviewController(FastasysDbContext db, IOptions<ConventionOptions> convention) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!await CanRead(false, ct)) return Forbid();

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
            : null;
        var active = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        var budgets = await db.FestivalBudgets.AsNoTracking().Where(row => row.ApprovedRevision > 0)
            .Include(row => row.Revisions.Where(item => item.Action == "approve" || item.Action == "correct")).ToListAsync(ct);
        var owners = await db.OrganizerAreas.AsNoTracking().ToDictionaryAsync(area => area.Id,
            area => new { da = area.NameDanish, en = area.NameEnglish }, ct);
        var allocations = await db.FestivalReceiptAllocations.AsNoTracking()
            .Where(item => item.Receipt.PostedAtUtc.HasValue && !item.Receipt.VoidedAtUtc.HasValue)
            .GroupBy(item => new { item.Receipt.Year, item.ScopeId, item.BudgetLineId, item.Post })
            .Select(group => new { group.Key.Year, group.Key.ScopeId, group.Key.BudgetLineId, group.Key.Post, Amount = group.Sum(item => item.Amount) })
            .ToListAsync(ct);
        var expenses = await db.FestivalReceipts.AsNoTracking().Where(row => row.PostedAtUtc.HasValue && !row.VoidedAtUtc.HasValue)
            .GroupBy(row => row.Year).Select(group => new { Year = group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Year, ct);

        var manualBank = await db.ParticipantBankPayments.AsNoTracking().Where(row => row.ReversedAt == null)
            .GroupBy(row => row.FestivalYear).Select(group => new { Year = group.Key, Amount = group.Sum(item => (decimal)item.Amount) })
            .ToDictionaryAsync(row => row.Year, row => row.Amount, ct);
        var results = budgets.Select(row => row.Year).Concat(allocations.Select(row => row.Year))
            .Concat(manualBank.Keys).Concat(active.HasValue ? [active.Value] : Array.Empty<int>()).Distinct().OrderDescending().Select(year =>
        {
            var approved = budgets.Where(row => row.Year == year)
                .SelectMany(row => FestivalBudgetController.Approved(row).Select(line => (row.ScopeId, Line: line))).ToArray();
            var currentNames = approved.ToDictionary(item => (item.ScopeId, item.Line.Id), item => item.Line.Post);
            var forYear = allocations.Where(row => row.Year == year)
                .Select(row => (row.ScopeId, Name: currentNames.GetValueOrDefault((row.ScopeId, row.BudgetLineId)) ?? row.Post, row.Amount))
                .ToArray();
            var names = approved.Select(item => (item.ScopeId, Name: item.Line.Post)).Concat(forYear.Select(item => (item.ScopeId, item.Name)))
                .GroupBy(item => (item.ScopeId, item.Name.ToUpperInvariant())).Select(group => group.First());
            var posts = names.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.ScopeId)
                .Select(item =>
                {
                    var lines = approved.Where(row => row.ScopeId == item.ScopeId &&
                        string.Equals(row.Line.Post, item.Name, StringComparison.OrdinalIgnoreCase)).Select(row => row.Line).ToArray();
                    var actual = forYear.Where(row => row.ScopeId == item.ScopeId &&
                        string.Equals(row.Name, item.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                    return new
                    {
                        item.ScopeId,
                        item.Name,
                        owner = owners.GetValueOrDefault(item.ScopeId),
                        budgetIncome = lines.Length > 0 ? lines.Where(line => line.Kind == "income").Sum(line => line.Quantity * line.UnitPrice) : (decimal?)null,
                        budgetExpense = lines.Length > 0 ? lines.Where(line => line.Kind == "expense").Sum(line => line.Quantity * line.UnitPrice) : (decimal?)null,
                        bookedExpense = actual.Length > 0 ? actual.Sum(row => row.Amount) : (decimal?)null,
                    };
                }).ToArray();
            return new
            {
                year,
                hasApprovedBudget = budgets.Any(row => row.Year == year),
                receiptCount = expenses.GetValueOrDefault(year)?.Count ?? 0,
                manualBankPayments = manualBank.TryGetValue(year, out var manual) ? manual : (decimal?)null,
                posts,
                scenarioLines = approved.Select(item => new
                {
                    item.ScopeId,
                    item.Line.Id,
                    item.Line.Title,
                    item.Line.Post,
                    item.Line.Kind,
                    item.Line.Quantity,
                    item.Line.UnitPrice,
                    owner = owners.GetValueOrDefault(item.ScopeId),
                }).ToArray(),
            };
        }).ToArray();
        if (tx is not null) await tx.CommitAsync(ct);
        return Ok(new { activeYear = active, years = results });
    }
    [HttpGet("scenario-baseline")]
    public async Task<IActionResult> ScenarioBaseline(CancellationToken ct)
    {
        if (!await CanRead(true, ct)) return Forbid();
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
            : null;
        var active = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        var baselineYear = active - 1;
        if (active is null) return Ok(new { activeYear = active, baselineYear, hasBaseline = false, approvedActiveNet = (decimal?)null, lines = Array.Empty<object>() });
        var approved = await db.FestivalBudgets.AsNoTracking().Where(row => row.ApprovedRevision > 0 &&
            (row.Year == baselineYear || row.Year == active))
            .Include(row => row.Revisions.Where(item => item.Action == "approve" || item.Action == "correct")).ToListAsync(ct);
        var owners = await db.OrganizerAreas.AsNoTracking()
            .ToDictionaryAsync(area => area.Id, area => new { da = area.NameDanish, en = area.NameEnglish }, ct);
        var baseline = approved.Where(row => row.Year == baselineYear).ToArray();
        var current = approved.Where(row => row.Year == active).ToArray();
        var lines = baseline.SelectMany(plan => FestivalBudgetController.Approved(plan).Select(line => new
        {
            plan.ScopeId,
            line.Id,
            line.Post,
            line.Title,
            line.Kind,
            line.Quantity,
            line.UnitPrice,
            owner = owners.GetValueOrDefault(plan.ScopeId),
        })).OrderBy(line => line.Post, StringComparer.CurrentCultureIgnoreCase).ThenBy(line => line.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var approvedActiveNet = current.Length == 0 ? (decimal?)null : current.SelectMany(FestivalBudgetController.Approved)
            .Sum(line => (line.Kind == "income" ? 1 : -1) * line.Quantity * line.UnitPrice);
        if (tx is not null) await tx.CommitAsync(ct);
        return Ok(new { activeYear = active, baselineYear, hasBaseline = baseline.Length > 0, approvedActiveNet, lines });
    }

    private async Task<bool> CanRead(bool allowBudgetReview, CancellationToken ct) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) &&
        await db.Users.AsNoTracking().AnyAsync(user => user.Id == id && user.IsActive && user.UserRoles.Any(role =>
            role.Role.Name == "Admin" || role.Role.RolePrivileges.Any(grant =>
                grant.Privilege.Key == "accounting_view" || grant.Privilege.Key == "accounting_edit" ||
                allowBudgetReview && grant.Privilege.Key == "budget_approve")), ct);

}
