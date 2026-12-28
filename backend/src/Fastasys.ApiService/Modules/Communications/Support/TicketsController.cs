using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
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
public class TicketsController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetTickets(CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is not { } actor) return Forbid();
        var tickets = await db
            .Tickets.AsNoTracking()
            .Where(t => actor.IsAdmin || t.CreatedById == actor.Id)
            .Select(t => new
            {
                t.Id,
                t.Title,
                t.Description,
                Status = t.Status.ToString(),
                CreatedBy = t.CreatedBy.Username,
                t.CreatedAt,
            })
            .ToListAsync(ct);
        return Ok(tickets);
    }

    [HttpPost]
    public async Task<IActionResult> CreateTicket([FromBody] CreateTicketDto dto, CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is not { } actor || (dto.UserId.HasValue && dto.UserId != actor.Id))
            return Forbid();

        var ticket = new Ticket
        {
            Title = dto.Title,
            Description = dto.Description,
            CreatedById = actor.Id,
            Status = TicketStatus.Open,
            CreatedAt = DateTime.UtcNow,
        };

        db.Tickets.Add(ticket);
        await db.SaveChangesAsync(ct);

        return Ok(
            new
            {
                ticket.Id,
                ticket.Title,
                ticket.Description,
                Status = ticket.Status.ToString(),
                CreatedBy = actor.Username,
                ticket.CreatedAt,
            }
        );
    }

    [HttpPost("{id:int}/messages")]
    public async Task<IActionResult> AddMessage(int id, [FromBody] AddTicketMessageDto dto, CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is not { } actor || (dto.UserId.HasValue && dto.UserId != actor.Id))
            return Forbid();

        if (!await db.Tickets.AnyAsync(t => t.Id == id && (actor.IsAdmin || t.CreatedById == actor.Id), ct))
            return NotFound(new { message = "Ticket not found" });

        var msg = new TicketMessage
        {
            TicketId = id,
            UserId = actor.Id,
            Content = dto.Content,
            CreatedAt = DateTime.UtcNow,
        };

        db.TicketMessages.Add(msg);
        await db.SaveChangesAsync(ct);

        return Ok(new { message = "Message added to ticket" });
    }

    private sealed record TicketActor(int Id, string Username, bool IsAdmin);

    private async Task<TicketActor?> CurrentActorAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        var signedAdmin = User.IsInRole(RequireActiveAdminFilter.Role);
        return await db.Users.AsNoTracking()
            .Where(user => user.Id == id && user.IsActive)
            .Select(user => new TicketActor(
                user.Id,
                user.Username,
                signedAdmin && user.UserRoles.Any(assignment => assignment.Role.Name == RequireActiveAdminFilter.Role)
            ))
            .SingleOrDefaultAsync(ct);
    }
}
