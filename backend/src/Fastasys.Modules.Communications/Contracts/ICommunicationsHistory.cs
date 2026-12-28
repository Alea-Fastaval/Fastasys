namespace Fastasys.Modules.Communications.Contracts;

public sealed record NewsletterEntry(int Id, string Subject, string Body, DateTime CreatedAt, DateTime? SentAt, int RecipientCount);
public sealed record SupportTicketEntry(int Id, string Title, string Description, string Status, string CreatedBy, DateTime CreatedAt);
public sealed record SupportActor(int Id, string Username, bool IsAdmin);

public interface ICommunicationsHistory
{
    Task<NewsletterEntry[]> NewslettersAsync(CancellationToken ct);
    Task<NewsletterEntry> CreateNewsletterAsync(string subject, string body, int recipientCount, CancellationToken ct);
    Task<SupportTicketEntry[]> TicketsAsync(SupportActor actor, CancellationToken ct);
    Task<SupportTicketEntry> CreateTicketAsync(SupportActor actor, string title, string description, CancellationToken ct);
    Task<bool> AddMessageAsync(SupportActor actor, int ticketId, string content, CancellationToken ct);
}
