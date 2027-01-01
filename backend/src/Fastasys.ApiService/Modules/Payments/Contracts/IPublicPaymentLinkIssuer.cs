namespace Fastasys.ApiService.Modules.Payments.Contracts;

public sealed record PaymentLinkSubject(int ParticipantId, int SubmissionId, int? SubmissionParticipantId,
    string? PasswordHash, bool Confirmed, bool IsAnnulled, bool CheckedIn, bool CheckoutEligible);

public interface IPublicPaymentLinkIssuer
{
    string? Issue(PaymentLinkSubject subject);
    bool IsSimulationEnabled { get; }
    bool IsHostedEnabled => false;
}
