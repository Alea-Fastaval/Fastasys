using Microsoft.Extensions.Logging;

namespace Fastasys.ApiService.Modules.Communications.Notifications;

// Simulated events retain status only, never the submitted address, phone, subject or content.
public record MockNotificationEvent(DateTime SimulatedAtUtc);

public interface IMockNotificationService
{
    Task SendEmailAsync(string recipientEmail, string subject, string body);
    Task SendSmsAsync(string phoneNumber, string messageText);
    IReadOnlyList<MockNotificationEvent> GetSentEmails();
    IReadOnlyList<MockNotificationEvent> GetSentSms();
}

public class MockNotificationService(ILogger<MockNotificationService> logger) : IMockNotificationService
{
    private const int HistoryLimit = 100;
    private readonly Queue<MockNotificationEvent> _emails = new();
    private readonly Queue<MockNotificationEvent> _sms = new();

    public Task SendEmailAsync(string recipientEmail, string subject, string body)
    {
        Record(_emails);
        logger.LogInformation("Mock email simulation recorded; no message sent");
        return Task.CompletedTask;
    }

    public Task SendSmsAsync(string phoneNumber, string messageText)
    {
        Record(_sms);
        logger.LogInformation("Mock SMS simulation recorded; no message sent");
        return Task.CompletedTask;
    }

    public IReadOnlyList<MockNotificationEvent> GetSentEmails() => Snapshot(_emails);

    public IReadOnlyList<MockNotificationEvent> GetSentSms() => Snapshot(_sms);

    private static void Record(Queue<MockNotificationEvent> events)
    {
        lock (events)
        {
            if (events.Count == HistoryLimit)
                events.Dequeue();
            events.Enqueue(new MockNotificationEvent(DateTime.UtcNow));
        }
    }

    private static IReadOnlyList<MockNotificationEvent> Snapshot(Queue<MockNotificationEvent> events)
    {
        lock (events)
        {
            return events.ToArray();
        }
    }
}
