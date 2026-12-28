using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Modules.Communications.Contracts;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Communications.Newsletters;

public record CreateNewsletterDto(string Subject, string Body);

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class NewslettersController(ICommunicationsHistory history, IParticipantEligibility participants) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetNewsletters(CancellationToken ct) => Ok(await history.NewslettersAsync(ct));

    [HttpPost]
    public async Task<IActionResult> CreateNewsletter([FromBody] CreateNewsletterDto dto, CancellationToken ct = default) =>
        Ok(await history.CreateNewsletterAsync(dto.Subject, dto.Body, await participants.CountAllAsync(ct), ct));
}
