using Fastasys.Modules.Communications.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Communications.Templates;

internal sealed class EmailTemplateEditor(CommunicationsDbContext db) : IEmailTemplateEditor
{
    public EmailTemplateSummary[] List() =>
        EmailTemplateCatalog
            .All.Values.OrderBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => new EmailTemplateSummary(t.Key, t.Name, t.Category, t.SourceStatus, Languages(t)))
            .ToArray();

    public async Task<EmailTemplateResult<EmailTemplateDetail>> GetAsync(string key, string lang, CancellationToken ct)
    {
        if (!EmailTemplateCatalog.All.TryGetValue(key, out var template) || !template.Versions.ContainsKey(lang))
            return new(EmailTemplateStatus.Missing);

        var current = await db
            .EmailTemplateOverrides.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Key == key && t.Language == lang, ct);
        return new(EmailTemplateStatus.Success, Detail(template, lang, current));
    }

    public async Task<EmailTemplateResult<EmailTemplateDetail>> UpdateAsync(
        string key,
        string lang,
        UpdateEmailTemplateRequest request,
        CancellationToken ct
    )
    {
        if (!EmailTemplateCatalog.All.TryGetValue(key, out var template) || !template.Versions.ContainsKey(lang))
            return new(EmailTemplateStatus.Missing);
        if (request.Revision is null or < 0)
            return new(EmailTemplateStatus.Invalid, Error: new("invalid_revision", "A non-negative revision is required."));
        if (EmailTemplateCatalog.Validate(template, request.Subject, request.Body) is { } error)
            return new(EmailTemplateStatus.Invalid, Error: error);

        var current = await db.EmailTemplateOverrides.SingleOrDefaultAsync(t => t.Key == key && t.Language == lang, ct);
        if ((current?.Revision ?? 0) != request.Revision)
            return RevisionConflict();

        var subject = request.Subject!;
        var body = request.Body!.ReplaceLineEndings("\n");
        if (current is null)
        {
            current = new EmailTemplateOverride
            {
                Key = key,
                Language = lang,
                Subject = subject,
                Body = body,
                Revision = 1,
            };
            db.EmailTemplateOverrides.Add(current);
        }
        else
        {
            current.Subject = subject;
            current.Body = body;
            current.Revision++;
        }

        // Another editor can save the first override between our read and insert.
        if (!await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true))
            return RevisionConflict();
        return new(EmailTemplateStatus.Success, Detail(template, lang, current));
    }

    public EmailTemplateResult<EmailTemplateText> Preview(string key, string lang, PreviewEmailTemplateRequest request)
    {
        if (!EmailTemplateCatalog.All.TryGetValue(key, out var template) || !template.Versions.ContainsKey(lang))
            return new(EmailTemplateStatus.Missing);
        if (EmailTemplateCatalog.Validate(template, request.Subject, request.Body) is { } error)
            return new(EmailTemplateStatus.Invalid, Error: error);
        return new(EmailTemplateStatus.Success, EmailTemplateCatalog.RenderPreview(template, request.Subject!, request.Body!));
    }

    private static EmailTemplateResult<EmailTemplateDetail> RevisionConflict() =>
        new(EmailTemplateStatus.Conflict, Error: new("revision_conflict", "This template was changed by another editor."));

    private static string[] Languages(EmailTemplateDefinition definition) =>
        definition.Versions.Keys.Order(StringComparer.Ordinal).ToArray();

    private static EmailTemplateDetail Detail(
        EmailTemplateDefinition template,
        string lang,
        EmailTemplateOverride? current
    ) =>
        new(
            template.Key,
            template.Name,
            template.Category,
            template.SourceStatus,
            Languages(template),
            lang,
            current?.Subject ?? template.Versions[lang].Subject,
            current?.Body ?? template.Versions[lang].Body,
            current?.Revision ?? 0,
            template.Placeholders,
            template.SourcePaths
        );
}
