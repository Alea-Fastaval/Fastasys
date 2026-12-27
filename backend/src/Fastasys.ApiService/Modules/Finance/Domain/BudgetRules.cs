using System.ComponentModel.DataAnnotations;

namespace Fastasys.ApiService.Modules.Finance.Domain;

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

internal enum BudgetChangeOutcome { Accepted, Invalid, Conflict }
internal sealed record BudgetTransition(BudgetChangeOutcome Outcome, string Stage, int ApprovedRevision, BudgetLine[] Lines, bool ReplaceLines);

internal static class BudgetRules
{
    public static BudgetTransition ChangeStage(string stage, int approvedRevision, string action, string? note,
        BudgetLine[]? input, BudgetLine[] lines)
    {
        var replaceLines = false;
        switch (action)
        {
            case "save" or "submit" when stage == "draft":
                if (!TryNormalize(input, out lines)) return Rejected(BudgetChangeOutcome.Invalid);
                if (action == "submit" && lines.Length == 0 && approvedRevision == 0)
                    return Rejected(BudgetChangeOutcome.Invalid);
                replaceLines = true;
                if (action == "submit") stage = "submitted";
                break;
            case "withdraw" when stage == "submitted":
            case "return" when stage == "submitted" && note is not null:
                stage = "draft";
                break;
            case "approve" when stage == "submitted":
                stage = "approved";
                approvedRevision++;
                break;
            case "revise" when stage == "approved":
                stage = "draft";
                break;
            case "correct" when stage == "approved" && note is not null:
                if (!TryNormalize(input, out lines)) return Rejected(BudgetChangeOutcome.Invalid);
                replaceLines = true;
                approvedRevision++;
                break;
            default:
                return Rejected(BudgetChangeOutcome.Conflict);
        }

        return new(BudgetChangeOutcome.Accepted, stage, approvedRevision, lines, replaceLines);

        BudgetTransition Rejected(BudgetChangeOutcome outcome) => new(outcome, stage, approvedRevision, lines, false);
    }

    public static BudgetTotals Totals(BudgetLine[] lines)
    {
        var income = lines.Where(row => row.Kind == "income").Sum(row => row.Quantity * row.UnitPrice);
        var expense = lines.Where(row => row.Kind == "expense").Sum(row => row.Quantity * row.UnitPrice);
        return new BudgetTotals(income, expense, income - expense);
    }

    public static PostSummary[] SummarizePosts(BudgetLine[] approved, BudgetLine[] working, IEnumerable<(string Post, decimal Amount)>? actual = null)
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

    public sealed record BudgetTotals(decimal Income, decimal Expense, decimal Net);
    public sealed record PostSummary(string Name, BudgetTotals? Approved, BudgetTotals? Proposed, decimal BookedExpense);

    public static bool TryNormalize(BudgetLine[]? input, out BudgetLine[] lines)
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

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
