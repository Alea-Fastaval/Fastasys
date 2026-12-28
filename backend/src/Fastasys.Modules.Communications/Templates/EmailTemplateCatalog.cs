using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fastasys.ApiService.Modules.Communications.Contracts;

namespace Fastasys.ApiService.Modules.Communications.Templates;

public sealed record EmailTemplatePlaceholder(string Key, string Label, string Example, bool Required);

public sealed record EmailTemplateText(string Subject, string Body);

public sealed record EmailTemplateDefinition(
    string Key,
    string Name,
    string Category,
    string SourceStatus,
    Dictionary<string, EmailTemplateText> Versions,
    EmailTemplatePlaceholder[] Placeholders,
    string[] SourcePaths
);

public sealed record EmailTemplateValidationError(string Code, string Message);

internal sealed class EmailTemplateAvailability : IEmailTemplateAvailability
{
    public bool Supports(string templateKey, string language) =>
        EmailTemplateCatalog.All.TryGetValue(templateKey, out var template) && template.Versions.ContainsKey(language);
}

internal static partial class EmailTemplateCatalog
{
    public const int SubjectLimit = 200;
    public const int BodyLimit = 20000;

    public static IReadOnlyDictionary<string, EmailTemplateDefinition> All { get; } = Load();

    [GeneratedRegex(@"\{\{([A-Za-z][A-Za-z0-9]*)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();

    public static EmailTemplateValidationError? Validate(
        EmailTemplateDefinition definition,
        string? subject,
        string? body
    )
    {
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > SubjectLimit || subject.Any(IsSubjectControl))
            return new("invalid_subject", "The subject must be one line of at most 200 characters.");
        if (string.IsNullOrWhiteSpace(body) || body.Length > BodyLimit || body.Any(IsBodyControl))
            return new("invalid_body", "The body must be plain text of at most 20000 characters.");

        var allowed = definition.Placeholders.ToDictionary(p => p.Key, StringComparer.Ordinal);
        HashSet<string> supplied = new(StringComparer.Ordinal);
        foreach (var field in new[] { subject, body })
        {
            var unmatched = PlaceholderPattern()
                .Replace(field, match =>
                {
                    supplied.Add(match.Groups[1].Value);
                    return "";
                });
            if (
                unmatched.Contains("{{", StringComparison.Ordinal) || unmatched.Contains("}}", StringComparison.Ordinal)
            )
                return new("invalid_placeholder", "Use the exact {{placeholderName}} form.");
        }

        if (supplied.Any(key => !allowed.ContainsKey(key)))
            return new("invalid_placeholder", "An unknown placeholder is present.");
        if (definition.Placeholders.Any(p => p.Required && !supplied.Contains(p.Key)))
            return new("missing_placeholder", "A required placeholder is missing.");
        if (
            PlaceholderPattern().Matches(subject).Any(match => match.Groups[1].Value is not ("eventYear" or "siteName"))
        )
            return new(
                "invalid_subject",
                "Only the event year or service name can be used as placeholders in the subject."
            );
        return null;
    }

    public static EmailTemplateText RenderPreview(EmailTemplateDefinition definition, string subject, string body)
    {
        var examples = definition.Placeholders.ToDictionary(p => p.Key, p => p.Example, StringComparer.Ordinal);
        // Preview values come exclusively from the versioned synthetic catalog.
        return Render(subject, body, examples);
    }

    public static EmailTemplateText Render(
        string subject, string body, IReadOnlyDictionary<string, string> values)
    {
        string Replace(string value) => PlaceholderPattern().Replace(value,
            match => values.GetValueOrDefault(match.Groups[1].Value, string.Empty));
        return new(Replace(subject), Replace(body));
    }

    private static bool IsSubjectControl(char character) =>
        char.IsControl(character)
        || char.GetUnicodeCategory(character) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    private static bool IsBodyControl(char character) =>
        char.IsControl(character) && character is not ('\n' or '\r' or '\t');

    private static Dictionary<string, EmailTemplateDefinition> Load()
    {
        using var stream = typeof(EmailTemplateCatalog).Assembly.GetManifestResourceStream(
            "Fastasys.ApiService.Data.Seed.EmailTemplates.catalog.json"
        ) ?? throw new InvalidOperationException("The email template catalog was not embedded.");
        var catalog = JsonSerializer.Deserialize<EmailTemplateDefinition[]>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The email template catalog is empty.");

        foreach (var definition in catalog)
        {
            foreach (var version in definition.Versions)
            {
                if (Validate(definition, version.Value.Subject, version.Value.Body) is { } error)
                    throw new InvalidOperationException(
                        $"Invalid email template {definition.Key}/{version.Key}: {error.Code}."
                    );
            }
        }

        return catalog.ToDictionary(t => t.Key, StringComparer.Ordinal);
    }
}
