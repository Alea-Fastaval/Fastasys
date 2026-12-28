using Fastasys.ApiService.Data.Entities;

namespace Fastasys.Modules.Payments.Persistence;

internal sealed class Payment
{
    public int Id { get; set; }
    public int ParticipantId { get; set; }
    public PaymentParticipantReference Participant { get; set; } = null!;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "DKK";
    public string TransactionId { get; set; } = string.Empty;
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public string PaymentProvider { get; set; } = "fritid.dk";
    // Separate local transaction reference from provider debtor and invoice identifiers.
    public string? ProviderAccountReference { get; set; }
    public string? ProviderMemberId { get; set; }
    public string? ProviderInvoiceId { get; set; }
    public string? CallbackData { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

internal sealed class PaymentParticipantReference { public int Id { get; set; } }
