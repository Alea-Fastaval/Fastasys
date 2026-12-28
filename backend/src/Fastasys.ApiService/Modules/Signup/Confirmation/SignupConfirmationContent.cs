using System.Globalization;

namespace Fastasys.ApiService.Modules.Signup.Confirmation;

// Shared placeholder and amount formatting; callers decide whether the link is a real or test capability.
internal sealed class SignupConfirmationContent(string language)
{
    private readonly CultureInfo culture = CultureInfo.GetCultureInfo(language == "da" ? "da-DK" : "en-GB");
    public string Text(string danish, string english) => language == "da" ? danish : english;
    private string Money(decimal amount) => amount.ToString("0.00", culture) + " DKK";

    public List<string> PaymentDetails(decimal total, decimal paid) =>
    [
        Text("I alt", "Total") + ": " + Money(total),
        Text("Allerede betalt", "Already paid") + ": " + Money(paid),
        Text("Restbeløb", "Remaining balance") + ": " + Money(Math.Max(0, total - paid)),
    ];

    public Dictionary<string, string> Values(int year, string participantId, string firstName,
        string summary, IEnumerable<string> paymentDetails, string registrationUrl, DateOnly? changeDeadline,
        string contactEmail) => new(StringComparer.Ordinal)
        {
            ["eventYear"] = year.ToString(CultureInfo.InvariantCulture),
            ["participantId"] = participantId,
            ["firstName"] = firstName,
            ["registrationSummary"] = summary,
            ["paymentDetails"] = string.Join("\n", paymentDetails),
            ["registrationLink"] = registrationUrl,
            ["changeDeadline"] = changeDeadline?.ToString("d MMMM yyyy", culture) ?? Text("se tilmeldingssiden", "see the registration page"),
            ["contactEmail"] = contactEmail,
        };
}
