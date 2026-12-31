namespace Fastasys.Modules.Communications.Contracts;

public sealed record StaffFeedbackRequest(string? Message, string[]? Categories);

public enum StaffFeedbackResult
{
    Sent,
    Invalid,
    Unavailable
}

public interface IStaffFeedbackSender
{
    Task<StaffFeedbackResult> SendAsync(StaffFeedbackRequest request, string senderName, CancellationToken ct);
}
