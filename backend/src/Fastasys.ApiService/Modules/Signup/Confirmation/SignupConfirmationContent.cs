using System.Globalization;

namespace Fastasys.ApiService.Modules.Signup.Confirmation;

// Shared placeholder and amount formatting; callers decide whether the link is a real or test capability.
internal sealed class SignupConfirmationContent(string language)
{
    private readonly CultureInfo culture = CultureInfo.GetCultureInfo(language == "da" ? "da-DK" : "en-GB");
    public string Text(string danish, string english) => language == "da" ? danish : english;
    private string Money(decimal amount)
    {
        if (language == "da") return amount.ToString("C2", culture);
        // Keep DKK in the English copy: en-GB's default currency is GBP.
        var number = (NumberFormatInfo)culture.NumberFormat.Clone();
        number.CurrencySymbol = "DKK";
        number.CurrencyPositivePattern = 2;
        number.CurrencyNegativePattern = 9;
        return amount.ToString("C2", number);
    }

    public List<string> PaymentDetails(decimal total, decimal paid) =>
    [
        Text("I alt", "Total") + ": " + Money(total),
        Text("Allerede betalt", "Already paid") + ": " + Money(paid),
        Text("Restbeløb", "Remaining balance") + ": " + Money(Math.Max(0, total - paid)),
    ];

    private Dictionary<string, string> Values(int year, string participantId, string firstName,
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

    public Dictionary<string, string> TemplateValues(string template, int year, string participantId, string firstName,
        string summary, IEnumerable<string> paymentDetails, string registrationUrl, DateOnly? changeDeadline, string contactEmail)
    {
        var values = Values(year, participantId, firstName, summary, paymentDetails, registrationUrl, changeDeadline, contactEmail);
        if (template is SignupConfirmationMail.JuniorTemplate or SignupConfirmationMail.ReserveTemplate or SignupConfirmationMail.JuniorOfferTemplate)
        {
            values["juniorContact"] = contactEmail;
        }
        if (template == SignupConfirmationMail.ReserveTemplate)
        {
            // No amount, payment demand or payment capability is included even if the draft has other charges.
            values.Remove("paymentDetails");
            values["waitlistNotice"] = Text(
                "Du er på venteliste til Fastaval Junior og er ikke endeligt tilmeldt. Dit deltagernummer er ikke en bekræftelse på en plads. Vi kan ikke garantere en plads. Hvis du får tilbudt en plads, skal du først betale det udestående beløb, før din deltagelse bekræftes. Du skal ikke betale noget nu.",
                "You are on the Fastaval Junior waiting list and are not finally registered. Your participant number does not confirm a place. We cannot guarantee a place. If you are offered a place, the outstanding amount must be paid before your participation is confirmed. Do not pay anything now.");
        }
        return values;
    }
}
