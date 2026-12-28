using Fastasys.ApiService.Modules.Finance.Domain;
using static Fastasys.ApiService.Modules.Finance.Domain.BudgetRules;
using static Fastasys.ApiService.Modules.Finance.Budgets.BudgetSnapshots;
using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.Modules.Finance.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Finance.Budgets;

internal sealed class FinanceBudgets(FinanceDbContext db) : IFinanceBudgets
{
    public async Task<object> ListAsync(int year, BudgetScope[] areas, BudgetAccess access, CancellationToken ct)
    {
        var visible = areas.Select(area => area.Id).Append(access.ReadAll ? 0 : -1).ToArray();
        var plans = await db.FestivalBudgets.AsNoTracking().Where(plan => plan.Year == year && visible.Contains(plan.ScopeId))
            .Include(plan => plan.Revisions.Where(revision => revision.Action == "approve" || revision.Action == "correct"))
            .ToDictionaryAsync(plan => plan.ScopeId, ct);
        var booked = await db.FestivalReceiptAllocations.AsNoTracking()
            .Where(item => visible.Contains(item.ScopeId) && item.Receipt.Year == year &&
                item.Receipt.PostedAtUtc.HasValue && !item.Receipt.VoidedAtUtc.HasValue)
            .GroupBy(item => new { item.ScopeId, item.BudgetLineId, item.Post })
            .Select(group => new { group.Key.ScopeId, group.Key.BudgetLineId, group.Key.Post, Amount = group.Sum(item => item.Amount) }).ToListAsync(ct);
        var scopes = areas.Where(area => !area.Archived || plans.ContainsKey(area.Id)).ToList();
        if (access.ReadAll) scopes.Insert(0, new BudgetScope(0, "Fælles poster", "Shared entries", null, false));
        return scopes.Select(scope =>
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
        }).ToArray();
    }

    public async Task<object> GetAsync(int year, BudgetScope scope, BudgetAccess access, CancellationToken ct) =>
        Detail(await Find(year, scope.Id, ct), scope, access);

    public async Task<FinanceResult> ChangeAsync(int year, BudgetScope scope, BudgetAccess access, BudgetCommand command, CancellationToken ct)
    {
        var scopeId = scope.Id;
        var plan = await Find(year, scopeId, ct);
        if (plan?.Stamp != command.Stamp) return new(FinanceStatus.Conflict);
        var isNew = plan is null;
        plan ??= new FestivalBudget { Year = year, ScopeId = scopeId, AreaId = scopeId == 0 ? null : scopeId };
        var note = Clean(command.Note);
        var lines = Parse(plan.WorkingLines);

        var transition = ChangeStage(plan.Stage, plan.ApprovedRevision, command.Action, note, command.Lines, lines);
        if (transition.Outcome == BudgetChangeOutcome.Invalid) return new(FinanceStatus.Invalid);
        if (transition.Outcome == BudgetChangeOutcome.Conflict) return new(FinanceStatus.Conflict);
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
        if (!await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true))
            return new(FinanceStatus.Conflict);
        return new(FinanceStatus.Ok, Detail(plan, scope, access));
    }

    private Task<FestivalBudget?> Find(int year, int scopeId, CancellationToken ct) =>
        db.FestivalBudgets.Include(plan => plan.Revisions).SingleOrDefaultAsync(plan => plan.Year == year && plan.ScopeId == scopeId, ct);

    private static object Detail(FestivalBudget? plan, BudgetScope scope, BudgetAccess access)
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

}
