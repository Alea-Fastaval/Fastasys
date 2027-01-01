using Fastasys.ApiService.Modules.Finance.Contracts;
using System.Text.Json;
using Fastasys.Modules.Finance.Persistence;
using Fastasys.ApiService.Modules.Finance.Domain;

namespace Fastasys.ApiService.Modules.Finance.Budgets;

internal static class BudgetSnapshots
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static BudgetLine[] Approved(FestivalBudget? plan) =>
        Parse(plan?.Revisions.SingleOrDefault(row => row.Version == plan.ApprovedRevision && row.Action is "approve" or "correct")?.Lines);

    public static BudgetLine[] Parse(string? json) => json is null ? [] : JsonSerializer.Deserialize<BudgetLine[]>(json, Json) ?? [];
    public static string Pack(BudgetLine[] lines) => JsonSerializer.Serialize(lines, Json);
}
