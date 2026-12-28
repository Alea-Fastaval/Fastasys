using Fastasys.Modules.Communications.Contracts;
using Fastasys.Modules.Communications.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Communications.History;

internal sealed class CommunicationsHistory(CommunicationsDbContext db) : ICommunicationsHistory
{
    public Task<NewsletterEntry[]> NewslettersAsync(CancellationToken ct) =>
        db.Newsletters.AsNoTracking().Select(row => new NewsletterEntry(row.Id, row.Subject, row.Body,
            row.CreatedAt, row.SentAt, row.RecipientCount)).ToArrayAsync(ct);

    public async Task<NewsletterEntry> CreateNewsletterAsync(string subject, string body, int recipientCount, CancellationToken ct)
    {
        var newsletter = new Newsletter
        {
            Subject = subject,
            Body = body,
            CreatedAt = DateTime.UtcNow,
            // No dispatch integration is active. The count is only an audience estimate.
            SentAt = null,
            RecipientCount = recipientCount,
        };
        db.Newsletters.Add(newsletter);
        await db.SaveChangesAsync(ct);
        return new(newsletter.Id, newsletter.Subject, newsletter.Body, newsletter.CreatedAt, newsletter.SentAt, newsletter.RecipientCount);
    }

    public Task<SupportTicketEntry[]> TicketsAsync(SupportActor actor, CancellationToken ct) =>
        db.Tickets.AsNoTracking().Where(t => actor.IsAdmin || t.CreatedById == actor.Id)
            .Select(t => new SupportTicketEntry(t.Id, t.Title, t.Description, t.Status.ToString(),
                t.CreatedBy.Username, t.CreatedAt)).ToArrayAsync(ct);

    public async Task<SupportTicketEntry> CreateTicketAsync(SupportActor actor, string title, string description, CancellationToken ct)
    {
        var ticket = new Ticket
        {
            Title = title,
            Description = description,
            CreatedById = actor.Id,
            Status = TicketStatus.Open,
            CreatedAt = DateTime.UtcNow
        };
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync(ct);
        return new(ticket.Id, ticket.Title, ticket.Description, ticket.Status.ToString(), actor.Username, ticket.CreatedAt);
    }

    public async Task<bool> AddMessageAsync(SupportActor actor, int ticketId, string content, CancellationToken ct)
    {
        if (!await db.Tickets.AnyAsync(t => t.Id == ticketId && (actor.IsAdmin || t.CreatedById == actor.Id), ct))
            return false;
        db.TicketMessages.Add(new TicketMessage { TicketId = ticketId, UserId = actor.Id, Content = content, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        return true;
    }
}
