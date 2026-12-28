using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Communications.Templates;

[ApiController]
[Authorize(Policy = "EmailTemplateView")]
[Route("api/management/email-templates")]
public sealed class EmailTemplatesController(IEmailTemplateEditor editor) : ControllerBase
{
    [HttpGet]
    public ActionResult<EmailTemplateSummary[]> List() => Ok(editor.List());

    [HttpGet("{key}/{lang}")]
    public async Task<ActionResult<EmailTemplateDetail>> Get(string key, string lang, CancellationToken ct) =>
        Map(await editor.GetAsync(key, lang, ct));

    [HttpPut("{key}/{lang}")]
    [Authorize(Policy = "EmailTemplateManagement")]
    public async Task<ActionResult<EmailTemplateDetail>> Update(
        string key, string lang, UpdateEmailTemplateRequest request, CancellationToken ct) =>
        Map(await editor.UpdateAsync(key, lang, request, ct));

    [HttpPost("{key}/{lang}/preview")]
    [Authorize(Policy = "EmailTemplateManagement")]
    public ActionResult<EmailTemplateText> Preview(string key, string lang, PreviewEmailTemplateRequest request) =>
        Map(editor.Preview(key, lang, request));

    private ActionResult<T> Map<T>(EmailTemplateResult<T> result) => result.Status switch
    {
        EmailTemplateStatus.Success => Ok(result.Value),
        EmailTemplateStatus.Missing => NotFound(),
        EmailTemplateStatus.Invalid => BadRequest(result.Error),
        EmailTemplateStatus.Conflict => Conflict(result.Error),
        _ => throw new InvalidOperationException("Unknown template outcome."),
    };
}
