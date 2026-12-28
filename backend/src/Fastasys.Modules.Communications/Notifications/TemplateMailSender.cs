using System.Net;
using System.Net.Mail;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Communications.Templates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fastasys.ApiService.Modules.Communications.Notifications;

internal sealed class TemplateMailSender(
    IImmediateMailTransport transport,
    IEmailTemplateEditor templates,
    ILogger<TemplateMailSender> logger
) : ITemplateMailSender
{
    public bool IsConfigured => transport.IsConfigured;

    public async Task<bool> SendAsync(
        string key, string language, string recipient, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        if (!IsConfigured || !MailAddress.TryCreate(recipient, out _))
            return false;

        try
        {
            var result = await templates.GetAsync(key, language, ct);
            if (result.Value is not { } template
                || !EmailTemplateCatalog.All.TryGetValue(key, out var definition)
                || EmailTemplateCatalog.Validate(definition, template.Subject, template.Body) is not null
                || definition.Placeholders.Any(p => p.Required && !values.ContainsKey(p.Key)))
                return false;

            var rendered = EmailTemplateCatalog.Render(template.Subject, template.Body, values);
            // Payment details are part of the signup-confirmation contract even if an older
            // organizer override omitted the optional placeholder. Preserve the approved text.
            if (key == "signup-confirmation" && !template.Body.Contains("{{paymentDetails}}", StringComparison.Ordinal)
                && values.TryGetValue("paymentDetails", out var details) && !string.IsNullOrWhiteSpace(details))
                rendered = rendered with { Body = rendered.Body + "\n\n" + details };
            return await transport.SendAsync(recipient, rendered.Subject, rendered.Body, ct);
        }
        catch (Exception)
        {
            // Neither message text, addresses, transport exceptions nor credentials are safe to log.
            logger.LogWarning("Template mail delivery failed.");
            return false;
        }
    }
}

internal interface IImmediateMailTransport
{
    bool IsConfigured { get; }
    Task<bool> SendAsync(string recipient, string subject, string body, CancellationToken ct);
}

internal sealed class SmtpMailTransport(IConfiguration configuration) : IImmediateMailTransport
{
    private IConfigurationSection Settings => configuration.GetSection("TemplateMail");

    public bool IsConfigured =>
        Settings.GetValue<bool>("Enabled")
        && !string.IsNullOrWhiteSpace(Settings["Host"])
        && Settings.GetValue<int>("Port", 587) is > 0 and <= 65535
        && MailAddress.TryCreate(Settings["From"], out _)
        && !string.IsNullOrWhiteSpace(Settings["Username"])
        && !string.IsNullOrWhiteSpace(Settings["Password"]);

    public async Task<bool> SendAsync(string recipient, string subject, string body, CancellationToken ct)
    {
        if (!IsConfigured)
            return false;
        using var message = new MailMessage(new MailAddress(Settings["From"]!), new MailAddress(recipient))
        {
            Subject = subject,
            Body = body,
            IsBodyHtml = false,
        };
        using var client = new SmtpClient(Settings["Host"]!, Settings.GetValue<int>("Port", 587))
        {
            EnableSsl = true, // STARTTLS is mandatory; no plaintext fallback or certificate override.
            Credentials = new NetworkCredential(Settings["Username"], Settings["Password"]),
            DeliveryMethod = SmtpDeliveryMethod.Network,
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await client.SendMailAsync(message, timeout.Token);
        return true;
    }
}
