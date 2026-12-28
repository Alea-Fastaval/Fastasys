using System.Net.Mail;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

public sealed class OnlinePaymentPilotOptions
{
    public const string Section = "OnlinePaymentPilot";
    public bool Enabled { get; set; }
    public bool IsolatedTestAccountConfirmed { get; set; }
    public int TestParticipantId { get; set; }
    public string ActiveProvider { get; set; } = ForeningLetPaymentProvider.ProviderKey;
    // Explicit isolated-data opt-in. The existing synthetic pilot remains the default.
    public bool UseParticipantContact { get; set; }
}

public sealed record HostedCheckout(string InvoiceId, decimal Amount, string? Url);

public sealed record PaymentContact(string FirstName, string LastName, string Email, string Mobile)
{
    public PaymentContact? Validated()
    {
        if (FirstName is null || LastName is null || Email is null || Mobile is null) return null;
        var contact = new PaymentContact(FirstName.Trim(), LastName.Trim(), Email.Trim(), Mobile.Trim());
        if (contact.FirstName.Length is 0 or > 128 || contact.LastName.Length > 256 || contact.Email.Length > 512
            || contact.Mobile.Length > 32 || contact.FirstName.Any(char.IsControl) || contact.LastName.Any(char.IsControl)
            || (contact.Email.Length > 0 && (!MailAddress.TryCreate(contact.Email, out var address) || address.Address != contact.Email))
            || (contact.Mobile.Length > 0 && (!contact.Mobile.Any(char.IsAsciiDigit)
                || contact.Mobile.Any(c => !char.IsAsciiDigit(c) && c is not ('+' or '-' or '(' or ')' or ' ')))))
            return null;
        return contact;
    }
}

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

    Task<string> CreateMemberAsync(int participantId, string reference, PaymentContact? contact, CancellationToken ct);
    Task UpdateMemberContactAsync(string memberId, PaymentContact contact, CancellationToken ct);
    bool IsAllowedCheckoutUrl(string url);
    Task<HostedCheckout> CreateInvoiceAsync(string memberId, decimal amount, string reference, CancellationToken ct);
    Task<HostedCheckout> GetInvoiceAsync(string invoiceId, string reference, CancellationToken ct);
    Task<PaymentEvidence> ReadEvidenceAsync(string memberId, string invoiceId, decimal amount, DateTime createdAt, CancellationToken ct);
}

// Never propagate provider response bodies, credentials, or checkout tokens into diagnostic logs.
public sealed class HostedPaymentProviderException() : Exception("The payment provider response could not be verified.");
