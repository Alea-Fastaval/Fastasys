using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Communications.Newsletters;

public record CreateNewsletterDto(string Subject, string Body);

[ApiController]
[Route("api/[controller]")]
public class NewslettersController(FastasysDbContext db, IParticipantEligibility participants) : ControllerBase
{
    [HttpGet]
    [Authorize]
    public async Task<IActionResult> GetNewsletters()
    {
        var items = await db.Newsletters.AsNoTracking().ToListAsync();
        return Ok(items);
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> CreateNewsletter([FromBody] CreateNewsletterDto dto, CancellationToken ct = default)
    {
        var newsletter = new Newsletter
        {
            Subject = dto.Subject,
            Body = dto.Body,
            CreatedAt = DateTime.UtcNow,
            SentAt = DateTime.UtcNow,
            RecipientCount = await participants.CountAllAsync(ct),
        };

        db.Newsletters.Add(newsletter);
        await db.SaveChangesAsync();
        return Ok(newsletter);
    }
}
