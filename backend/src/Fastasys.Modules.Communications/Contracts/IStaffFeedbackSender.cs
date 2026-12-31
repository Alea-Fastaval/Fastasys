namespace Fastasys.Modules.Communications.Contracts;

public sealed record StaffFeedbackRequest(string? Name, string? Message, string[]? Categories);

public enum StaffFeedbackResult
{
    Sent,
    Invalid,
    Unavailable
}

public interface IStaffFeedbackSender
{
    Task<StaffFeedbackResult> SendAsync(StaffFeedbackRequest request, CancellationToken ct);
}
