namespace Fastasys.ApiService.Modules.Payments.Hosted;

public sealed class OnlinePaymentPilotOptions
{
    public const string Section = "OnlinePaymentPilot";
    public bool Enabled { get; set; }
    public bool IsolatedTestAccountConfirmed { get; set; }
    public int TestParticipantId { get; set; }
}

public sealed record HostedCheckout(string InvoiceId, decimal Amount, string Url);

// Evidence from the provider's recorded payments, not a local accounting entry.
public enum PaymentEvidence
{
    AwaitingPayment,
    ExactPaymentObserved,
    ManualReviewRequired
}

public interface IHostedPaymentProvider
{
    string Key { get; }
    string AccountReference { get; }
    bool IsConfigured { get; }

    Task<string> CreateMemberAsync(int participantId, string reference, CancellationToken ct);
    Task<HostedCheckout> CreateInvoiceAsync(string memberId, decimal amount, string reference, CancellationToken ct);
    Task<HostedCheckout> GetInvoiceAsync(string invoiceId, string reference, CancellationToken ct);
    Task<PaymentEvidence> ReadEvidenceAsync(string memberId, string invoiceId, decimal amount, DateTime createdAt, CancellationToken ct);
}

// Never propagate provider response bodies, credentials, or checkout tokens into diagnostic logs.
public sealed class HostedPaymentProviderException() : Exception("The payment provider response could not be verified.");
