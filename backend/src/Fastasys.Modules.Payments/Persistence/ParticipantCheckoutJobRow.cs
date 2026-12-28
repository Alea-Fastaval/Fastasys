using Fastasys.ApiService.Modules.Payments.Contracts;

namespace Fastasys.Modules.Payments.Persistence;

internal sealed class ParticipantCheckoutJobRow
{
    public int SubmissionId { get; set; }
    public int ParticipantId { get; set; }
    public ParticipantCheckoutState State { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public string? TransactionId { get; set; }
    public decimal? Amount { get; set; }
    public string? Reason { get; set; }
}

internal sealed class CheckoutSubmissionReference { public int Id { get; set; } }
