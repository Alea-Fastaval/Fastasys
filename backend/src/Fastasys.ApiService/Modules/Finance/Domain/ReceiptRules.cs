using Fastasys.ApiService.Modules.Finance.Receipts;

namespace Fastasys.ApiService.Modules.Finance.Domain;

internal static class ReceiptRules
{
    public static bool IsValidDraft(ReceiptInput input, DateOnly today) => !(input.Date == default || input.Date > today || !Money(input.Amount) ||
            string.IsNullOrWhiteSpace(input.Description) || string.IsNullOrWhiteSpace(input.Purchaser) ||
            input.Allocations.Any(item => item is null || !Money(item.Amount)) ||
            input.Allocations.Sum(item => item.Amount) > input.Amount ||
            input.Allocations.Select(item => (item.ScopeId, item.BudgetLineId)).Distinct().Count() != input.Allocations.Length);

    private static bool Money(decimal amount) => amount is > 0 and <= 1000000000 && decimal.Round(amount, 2) == amount;

    public static string? Extension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("%PDF-"u8)) return "pdf";
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "png";
        if (bytes.StartsWith(new byte[] { 255, 216, 255 })) return "jpg";
        return null;
    }
}
