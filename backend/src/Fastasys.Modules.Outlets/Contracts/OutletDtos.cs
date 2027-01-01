using System.ComponentModel.DataAnnotations;

namespace Fastasys.ApiService.Modules.Outlets.Contracts;

public record SalesOutletDto(int Id, string Name, string Description, bool IsActive, bool CanManageProducts, bool CanManageMembers);

public record SalesOutletValues(
    [Required, StringLength(160)] string Name,
    [StringLength(4000)] string? Description,
    bool? IsActive = null
);

public record SalesOutletProductDto(
    int Id, int OutletId, string Name, string Description, decimal Price, int? Stock, string Category, bool IsActive, string? Sku
);

public record CreateSalesOutletProduct(
    [Required, StringLength(160)] string Name,
    [StringLength(4000)] string? Description,
    [Range(typeof(decimal), "0", "1000000000")] decimal Price,
    [StringLength(160)] string? Category,
    [Range(0, int.MaxValue)] int? Stock = null,
    [StringLength(64)] string? Sku = null
);

public record UpdateSalesOutletProduct(
    [Required, StringLength(160)] string Name,
    [StringLength(4000)] string? Description,
    [Range(typeof(decimal), "0", "1000000000")] decimal Price,
    [StringLength(160)] string? Category,
    bool? IsActive = null,
    [StringLength(64)] string? Sku = null
);

public record SalesOutletMemberDto(int UserId, string Username, string DisplayName, string Role);

public record SalesOutletCandidateDto(int UserId, string Username, string DisplayName);

public record SalesOutletMemberValues([Required] string Role);
