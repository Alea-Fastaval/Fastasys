using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Payments.Hosted;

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
    // A provider POST is preceded by a committed stage transition. Legacy incomplete
    // attempts have unknown provenance and are never resumed automatically.
    public CheckoutPreparationStage CheckoutStage { get; set; }
    public string? ProtectedCheckoutUrl { get; set; }
    public DateTime? CheckoutVerifiedAt { get; set; }
    // A real participant checkout is correlated to its original confirmed signup and
    // canonical prepaid balance. Staff-pilot/legacy payments are not auto-reconciled.
    public int? SignupSubmissionId { get; set; }
    public int? ExpectedAmountPaid { get; set; }
    public DateTime? ReconcileAfter { get; set; }
    public string? ReconciliationReviewReason { get; set; }
    // Opt-in receipt mail, distinct from the signup confirmation. Historical/manual payments remain null.
    public PaymentReceiptMailState? ReceiptMailState { get; set; }
    public string? ProtectedReceiptSnapshot { get; set; }
    public DateTime? ReceiptMailUpdatedAt { get; set; }
    public string? ReceiptMailReason { get; set; }
    public DateTime? ManuallyClosedAt { get; set; }
    public int? ManuallyClosedBy { get; set; }
    public string? ManualClosureReason { get; set; }
    public string? CallbackData { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

internal sealed class PaymentParticipantReference { public int Id { get; set; } }


internal enum CheckoutPreparationStage
{
    LegacyUnknown,
    Reserved,
    MemberCreating,
    MemberKnown,
    InvoiceCreating,
    InvoiceKnown,
}
