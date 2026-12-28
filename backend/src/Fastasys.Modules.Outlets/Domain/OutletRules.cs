namespace Fastasys.ApiService.Modules.Outlets.Domain;

internal static class OutletRules
{
    public static bool HasInvalidText(params string?[] values) => values.Any(value => value?.Contains('\0') == true);
    public static bool HasValidPricePrecision(decimal price) => decimal.Round(price, 2) == price;
    public static string? NormalizeSku(string? sku) => string.IsNullOrWhiteSpace(sku) ? null : sku.Trim().ToUpperInvariant();
}
