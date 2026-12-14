using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

[Table("festival_receipts")]
public class FestivalReceipt
{
    public int Id { get; set; }
    public int Year { get; set; }
    public Guid Stamp { get; set; }
    public DateOnly Date { get; set; }
    public string Description { get; set; } = "";
    public string Purchaser { get; set; } = "";
    public string? Note { get; set; }
    public decimal Amount { get; set; }
    public bool IsPersonalExpense { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public int? PostedBy { get; set; }
    public DateTime? PostedAtUtc { get; set; }
    public int? VoidedBy { get; set; }
    public DateTime? VoidedAtUtc { get; set; }
    public string? VoidReason { get; set; }
    public int? ReimbursementRecordedBy { get; set; }
    public DateOnly? ReimbursedOn { get; set; }
    public ICollection<FestivalReceiptAllocation> Allocations { get; set; } = [];
}

[Table("festival_receipt_allocations")]
public class FestivalReceiptAllocation
{
    public int ReceiptId { get; set; }
    public FestivalReceipt Receipt { get; set; } = null!;
    public int ScopeId { get; set; }
    public Guid BudgetLineId { get; set; }
    public int BudgetVersion { get; set; }
    public string Post { get; set; } = "";
    public string LineTitle { get; set; } = "";
    public decimal Amount { get; set; }
}

[Table("festival_receipt_attachments")]
public class FestivalReceiptAttachment
{
    public int ReceiptId { get; set; }
    public byte[] Bytes { get; set; } = [];
    public string Extension { get; set; } = "";
}
