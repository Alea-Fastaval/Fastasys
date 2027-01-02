using System.ComponentModel.DataAnnotations;

namespace Fastasys.ApiService.Modules.Finance.Contracts;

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
