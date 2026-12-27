namespace Fastasys.ApiService.Modules.Signup.Confirmation;

internal static class ReviewedPriceRules
{
    internal static string? Refusal(decimal? reviewedTotal, int? reviewedPaid, decimal total, int paid) =>
        reviewedTotal == null || reviewedPaid == null ? "review_required"
        : reviewedTotal != total || reviewedPaid != paid ? "price_changed" : null;
}
