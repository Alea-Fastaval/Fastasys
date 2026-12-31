using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.Modules.Communications.Contracts;
using Microsoft.Extensions.Logging;

namespace Fastasys.Modules.Communications.Feedback;

internal sealed class StaffFeedbackSender(IImmediateMailTransport transport, ILogger<StaffFeedbackSender> logger)
    : IStaffFeedbackSender
{
    private const string Recipient = "it@fastaval.dk";
    private static readonly Dictionary<string, string> Categories = new(StringComparer.Ordinal)
    {
        ["feature"] = "Feature request",
        ["bug"] = "Bug report",
        ["design"] = "Design",
        ["functionality"] = "Functionality",
        ["other"] = "Other"
    };

    public async Task<StaffFeedbackResult> SendAsync(StaffFeedbackRequest request, CancellationToken ct)
    {
        var name = request.Name?.Trim();
        var message = request.Message?.Trim();
        var selected = request.Categories ?? [];
        if (name?.Length > 120 || name?.Any(char.IsControl) == true
            || string.IsNullOrWhiteSpace(message) || message.Length > 5000
            || message.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))
            || selected.Length > Categories.Count
            || selected.Any(category => category is null || !Categories.ContainsKey(category)))
            return StaffFeedbackResult.Invalid;

        if (!transport.IsConfigured)
            return StaffFeedbackResult.Unavailable;

        // Only fixed category labels are used in headers. The name is voluntary and
        // no account identifier or email address is included in the delivered message.
        var labels = Categories.Where(category => selected.Contains(category.Key, StringComparer.Ordinal))
            .Select(category => category.Value).ToArray();
        var categoryText = labels.Length == 0 ? "General feedback" : string.Join(" / ", labels);
        var body = $"Categories: {categoryText}\nName: {(string.IsNullOrEmpty(name) ? "Not provided" : name)}\n\n{message}";
        try
        {
            return await transport.SendAsync(Recipient, $"[FastaSys] {categoryText}", body, ct)
                ? StaffFeedbackResult.Sent
                : StaffFeedbackResult.Unavailable;
        }
        catch (Exception)
        {
            // Never log feedback text, contact details or SMTP exception content.
            logger.LogWarning("Staff feedback delivery failed.");
            return StaffFeedbackResult.Unavailable;
        }
    }
}
