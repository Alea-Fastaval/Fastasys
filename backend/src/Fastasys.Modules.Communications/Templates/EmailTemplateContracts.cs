namespace Fastasys.ApiService.Modules.Communications.Templates;

public sealed record EmailTemplateSummary(
    string Key,
    string Name,
    string Category,
    string SourceStatus,
    string[] Languages
);

public sealed record EmailTemplateDetail(
    string Key,
    string Name,
    string Category,
    string SourceStatus,
    string[] Languages,
    string Language,
    string Subject,
    string Body,
    int Revision,
    EmailTemplatePlaceholder[] Placeholders,
    string[] SourcePaths
);

public sealed record UpdateEmailTemplateRequest(string? Subject, string? Body, int? Revision);

public sealed record PreviewEmailTemplateRequest(string? Subject, string? Body);

public enum EmailTemplateStatus { Success, Missing, Invalid, Conflict }

public sealed record EmailTemplateResult<T>(EmailTemplateStatus Status, T? Value = default, EmailTemplateValidationError? Error = null);

public interface IEmailTemplateEditor
{
    EmailTemplateSummary[] List();
    Task<EmailTemplateResult<EmailTemplateDetail>> GetAsync(string key, string lang, CancellationToken ct);
    Task<EmailTemplateResult<EmailTemplateDetail>> UpdateAsync(string key, string lang, UpdateEmailTemplateRequest request, CancellationToken ct);
    EmailTemplateResult<EmailTemplateText> Preview(string key, string lang, PreviewEmailTemplateRequest request);
}
