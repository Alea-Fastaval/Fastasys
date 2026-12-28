namespace Fastasys.Modules.Outlets.Persistence;

internal sealed class SalesOutlet
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public ICollection<SalesOutletMember> Members { get; set; } = new List<SalesOutletMember>();
}

internal enum SalesOutletRole
{
    Viewer,
    Manager,
}

internal sealed class SalesOutletMember
{
    public int OutletId { get; set; }
    public SalesOutlet Outlet { get; set; } = null!;
    public int UserId { get; set; }
    public OutletUser User { get; set; } = null!;
    public SalesOutletRole Role { get; set; }
}

internal sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int? Stock { get; set; }
    public string Category { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public int OutletId { get; set; }
    public SalesOutlet Outlet { get; set; } = null!;
    public string? Sku { get; set; }

    public ICollection<Sale> Sales { get; set; } = new List<Sale>();
}

internal sealed class Sale
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int? ParticipantId { get; set; }
    public OutletParticipant? Participant { get; set; }
    public int Quantity { get; set; } = 1;
    public decimal TotalAmount { get; set; }
    public DateTime SaleDate { get; set; } = DateTime.UtcNow;
}

// Principal keys are read-only and excluded from module migrations.
internal sealed class OutletUser
{
    public int Id { get; set; }
}

internal sealed class OutletParticipant
{
    public int Id { get; set; }
}
