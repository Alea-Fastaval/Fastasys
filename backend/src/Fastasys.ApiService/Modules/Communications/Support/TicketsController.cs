using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Communications.Support;

public record CreateTicketDto(string Title, string Description, int UserId);

public record AddTicketMessageDto(int UserId, string Content);

[ApiController]
[Route("api/[controller]")]
public class TicketsController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    [Authorize]
    public async Task<IActionResult> GetTickets()
    {
        var tickets = await db
            .Tickets.Include(t => t.CreatedBy)
            .AsNoTracking()
            .Select(t => new
            {
                t.Id,
                t.Title,
                t.Description,
                Status = t.Status.ToString(),
                CreatedBy = t.CreatedBy.Username,
                t.CreatedAt,
            })
            .ToListAsync();
        return Ok(tickets);
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> CreateTicket([FromBody] CreateTicketDto dto)
    {
        var username = await db.Users.AsNoTracking().Where(user => user.Id == dto.UserId).Select(user => user.Username).SingleOrDefaultAsync();
        if (username == null)
            return NotFound(new { message = "User not found" });

        var ticket = new Ticket
        {
            Title = dto.Title,
            Description = dto.Description,
            CreatedById = dto.UserId,
            Status = TicketStatus.Open,
            CreatedAt = DateTime.UtcNow,
        };

        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        return Ok(
            new
            {
                ticket.Id,
                ticket.Title,
                ticket.Description,
                Status = ticket.Status.ToString(),
                CreatedBy = username,
                ticket.CreatedAt,
            }
        );
    }

    [HttpPost("{id:int}/messages")]
    [Authorize]
    public async Task<IActionResult> AddMessage(int id, [FromBody] AddTicketMessageDto dto)
    {
        var ticket = await db.Tickets.FindAsync(id);
        if (ticket == null)
            return NotFound(new { message = "Ticket not found" });

        var msg = new TicketMessage
        {
            TicketId = id,
            UserId = dto.UserId,
            Content = dto.Content,
            CreatedAt = DateTime.UtcNow,
        };

        db.TicketMessages.Add(msg);
        await db.SaveChangesAsync();

        return Ok(new { message = "Message added to ticket" });
    }
}
