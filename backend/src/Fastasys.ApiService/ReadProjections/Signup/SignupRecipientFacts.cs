using System.Net.Mail;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.ReadProjections.Signup;

// A confirmed registration consists of page objects with field-value pairs. Only its unique
// participant email is authoritative; never infer a recipient from guardian or arbitrary contact fields.
public static class SignupRecipientFacts
{
    public static string? AuthorizedRecipient(Participant participant, SignupSubmission submission)
    {
        var current = participant.Email.Trim();
        if (!MailAddress.TryCreate(current, out var validated) || validated.Address != current) return null;
        try
        {
            using var document = JsonDocument.Parse(submission.Data);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            string? found = null;
            foreach (var page in document.RootElement.EnumerateObject())
            {
                if (page.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var field in page.Value.EnumerateObject())
                {
                    if (field.Name != "email") continue;
                    if (found is not null || field.Value.ValueKind != JsonValueKind.String) return null;
                    found = field.Value.GetString()?.Trim() ?? "";
                }
            }
            return string.Equals(found, current, StringComparison.Ordinal) ? current : null;
        }
        catch (JsonException) { return null; }
    }
}
