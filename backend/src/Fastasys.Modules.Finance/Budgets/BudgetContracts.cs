using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Modules.Finance.Domain;
using Fastasys.ApiService.Modules.Finance.Contracts;

namespace Fastasys.ApiService.Modules.Finance.Budgets;

public record BudgetCommand(
    Guid? Stamp,
    [Required, RegularExpression("^(save|submit|withdraw|return|approve|revise|correct)$")] string Action,
    [MaxLength(500)] BudgetLine[]? Lines,
    [StringLength(1000)] string? Note
);

public sealed record BudgetScope(int Id, string NameDanish, string? NameEnglish, string? Subcategory, bool Archived);
public sealed record BudgetAccess(int ActorId, bool Review, bool ReadAll, int[] Areas, int[] EditableAreas)
{
    public bool CanRead(int scopeId) => ReadAll || Areas.Contains(scopeId);
    public bool CanDraft(int scopeId) => Review || EditableAreas.Contains(scopeId);
}

public interface IFinanceBudgets
{
    Task<object> ListAsync(int year, BudgetScope[] areas, BudgetAccess access, CancellationToken ct);
    Task<object> GetAsync(int year, BudgetScope scope, BudgetAccess access, CancellationToken ct);
    Task<FinanceResult> ChangeAsync(int year, BudgetScope scope, BudgetAccess access, BudgetCommand command, CancellationToken ct);
}
