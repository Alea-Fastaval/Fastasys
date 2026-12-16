using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Controllers;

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

[ApiController]
[Authorize(Policy = "EmailTemplateView")]
[Route("api/management/email-templates")]
public sealed class EmailTemplatesController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    public ActionResult<EmailTemplateSummary[]> List() =>
        Ok(
            EmailTemplateCatalog
                .All.Values.OrderBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => new EmailTemplateSummary(t.Key, t.Name, t.Category, t.SourceStatus, Languages(t)))
                .ToArray()
        );

    [HttpGet("{key}/{lang}")]
    public async Task<ActionResult<EmailTemplateDetail>> Get(string key, string lang, CancellationToken ct)
    {
        if (!EmailTemplateCatalog.All.TryGetValue(key, out var template) || !template.Versions.ContainsKey(lang))
            return NotFound();

        var current = await db
            .EmailTemplateOverrides.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Key == key && t.Language == lang, ct);
        return Ok(Detail(template, lang, current));
    }

    [HttpPut("{key}/{lang}")]
    [Authorize(Policy = "EmailTemplateManagement")]
    public async Task<ActionResult<EmailTemplateDetail>> Update(
        string key,
        string lang,
        UpdateEmailTemplateRequest request,
        CancellationToken ct
    )
    {
        if (!EmailTemplateCatalog.All.TryGetValue(key, out var template) || !template.Versions.ContainsKey(lang))
            return NotFound();
        if (request.Revision is null or < 0)
            return BadRequest(
                new EmailTemplateValidationError("invalid_revision", "A non-negative revision is required.")
            );
        if (EmailTemplateCatalog.Validate(template, request.Subject, request.Body) is { } error)
            return BadRequest(error);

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

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return RevisionConflict();
        }
        catch (DbUpdateException e)
            when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another editor saved the first override between our read and insert.
            return RevisionConflict();
        }
        return Ok(Detail(template, lang, current));
    }

    [HttpPost("{key}/{lang}/preview")]
    [Authorize(Policy = "EmailTemplateManagement")]
    public ActionResult<EmailTemplateText> Preview(string key, string lang, PreviewEmailTemplateRequest request)
    {
        if (!EmailTemplateCatalog.All.TryGetValue(key, out var template) || !template.Versions.ContainsKey(lang))
            return NotFound();
        if (EmailTemplateCatalog.Validate(template, request.Subject, request.Body) is { } error)
            return BadRequest(error);
        return Ok(EmailTemplateCatalog.RenderPreview(template, request.Subject!, request.Body!));
    }

    private ConflictObjectResult RevisionConflict() =>
        Conflict(new EmailTemplateValidationError("revision_conflict", "This template was changed by another editor."));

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
