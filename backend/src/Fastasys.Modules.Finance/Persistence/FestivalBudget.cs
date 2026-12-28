using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.Modules.Finance.Persistence;

[Table("festival_budgets")]
internal sealed class FestivalBudget
{
    public int Year { get; set; }
    public int ScopeId { get; set; }
    public int? AreaId { get; set; }
    public Guid Stamp { get; set; }
    public string Stage { get; set; } = "draft";
    public string WorkingLines { get; set; } = "[]";
    public int ApprovedRevision { get; set; }
    public ICollection<FestivalBudgetRevision> Revisions { get; set; } = [];
}

[Table("festival_budget_revisions")]
internal sealed class FestivalBudgetRevision
{
    public int Year { get; set; }
    public int ScopeId { get; set; }
    public int Number { get; set; }
    public int Version { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Lines { get; set; } = "[]";
    public int ActorId { get; set; }
    public DateTime AtUtc { get; set; }
    public string? Note { get; set; }
}
