using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.Modules.Communications.Contracts;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Communications.Support;

// UserId is optional for older clients. It can never override the authenticated actor.
public record CreateTicketDto(string Title, string Description, int? UserId = null);

public record AddTicketMessageDto(string Content, int? UserId = null);

[ApiController]
[Route("api/[controller]")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class TicketsController(FastasysDbContext db, ICommunicationsHistory history) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetTickets(CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is not { } actor) return Forbid();
        return Ok(await history.TicketsAsync(actor, ct));
    }

    [HttpPost]
    public async Task<IActionResult> CreateTicket([FromBody] CreateTicketDto dto, CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is not { } actor || (dto.UserId.HasValue && dto.UserId != actor.Id))
            return Forbid();
        return Ok(await history.CreateTicketAsync(actor, dto.Title, dto.Description, ct));
    }

    [HttpPost("{id:int}/messages")]
    public async Task<IActionResult> AddMessage(int id, [FromBody] AddTicketMessageDto dto, CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is not { } actor || (dto.UserId.HasValue && dto.UserId != actor.Id))
            return Forbid();
        if (!await history.AddMessageAsync(actor, id, dto.Content, ct))
            return NotFound(new { message = "Ticket not found" });
        return Ok(new { message = "Message added to ticket" });
    }

    private async Task<SupportActor?> CurrentActorAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        var signedAdmin = User.IsInRole(RequireActiveAdminFilter.Role);
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == id && user.IsActive)
            .Select(user => new SupportActor(
                user.Id,
                user.Username,
                signedAdmin && user.UserRoles.Any(assignment => assignment.Role.Name == RequireActiveAdminFilter.Role)
            ))
            .SingleOrDefaultAsync(ct);
    }
}
