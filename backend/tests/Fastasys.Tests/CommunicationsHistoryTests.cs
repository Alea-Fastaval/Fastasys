using Fastasys.Modules.Communications.Persistence;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Newsletters;
using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.ApiService.Modules.Communications.Support;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fastasys.Tests;

public sealed class CommunicationsHistoryTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OnlyCurrentAdminsMayUseLegacyMockAndNewsletterEndpointsWithoutDispatchingOrRetainingPayloads()
    {
        const string emails = "/api/notifications/emails";
        const string email = "/api/notifications/email";
        const string sms = "/api/notifications/sms";
        const string newsletters = "/api/newsletters";
        const string privateMarker = "synthetic-private-marker";
        var helper = new TestHelper(factory);
        using var guest = factory.CreateClient();
        using var staff = await helper.CreateClientWithPrivilegeAsync("send_participant_notification_edit");
        using var admin = await helper.CreateAdminClientAsync();
        var mock = Assert.IsType<MockNotificationService>(factory.Services.GetRequiredService<IMockNotificationService>());
        var emailInput = new SendEmailDto($"{privateMarker}@example.invalid", privateMarker, privateMarker);
        var smsInput = new SendSmsDto("+4500000000", privateMarker);
        var newsletterInput = new CreateNewsletterDto("Synthetic newsletter", "Synthetic body");

        foreach (var (client, status) in new[]
        {
            (guest, HttpStatusCode.Unauthorized),
            (staff, HttpStatusCode.Forbidden),
        })
        {
            Assert.Equal(status, (await client.PostAsJsonAsync(email, emailInput, Ct)).StatusCode);
            Assert.Equal(status, (await client.PostAsJsonAsync(sms, smsInput, Ct)).StatusCode);
            Assert.Equal(status, (await client.GetAsync(emails, Ct)).StatusCode);
            Assert.Equal(status, (await client.GetAsync(sms, Ct)).StatusCode);
            Assert.Equal(status, (await client.GetAsync(newsletters, Ct)).StatusCode);
            Assert.Equal(status, (await client.PostAsJsonAsync(newsletters, newsletterInput, Ct)).StatusCode);
        }
        Assert.Empty(mock.GetSentEmails());
        Assert.Empty(mock.GetSentSms());

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var communications = scope.ServiceProvider.GetRequiredService<CommunicationsDbContext>();
        Assert.False(await communications.Newsletters.AnyAsync(Ct));

        using var sentEmail = await admin.PostAsJsonAsync(email, emailInput, Ct);
        using var sentSms = await admin.PostAsJsonAsync(sms, smsInput, Ct);
        sentEmail.EnsureSuccessStatusCode();
        sentSms.EnsureSuccessStatusCode();
        Assert.True((await sentEmail.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("simulated").GetBoolean());
        Assert.True((await sentSms.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("simulated").GetBoolean());
        foreach (var path in new[] { emails, sms })
        {
            using var history = await admin.GetAsync(path, Ct);
            history.EnsureSuccessStatusCode();
            Assert.Contains("no-store", history.Headers.CacheControl!.ToString());
            var raw = await history.Content.ReadAsStringAsync(Ct);
            Assert.DoesNotContain(privateMarker, raw);
            Assert.DoesNotContain(smsInput.PhoneNumber, raw);
            var events = JsonSerializer.Deserialize<JsonElement>(raw).EnumerateArray();
            Assert.Equal("simulatedAtUtc", Assert.Single(Assert.Single(events).EnumerateObject()).Name);
        }

        db.Participants.Add(new Participant { FirstName = "Synthetic annulled", IsAnnulled = true });
        await db.SaveChangesAsync(Ct);
        var expectedCount = await db.Participants.CountAsync(Ct);
        using var newsletter = await admin.PostAsJsonAsync(newsletters, newsletterInput, Ct);
        newsletter.EnsureSuccessStatusCode();
        var stored = (await newsletter.Content.ReadFromJsonAsync<Newsletter>(Ct))!;
        Assert.Equal(expectedCount, stored.RecipientCount);
        Assert.Null(stored.SentAt);
        Assert.Equal(stored.Id, (await communications.Newsletters.SingleAsync(Ct)).Id);
        Assert.Single(mock.GetSentEmails());
        Assert.Single(mock.GetSentSms());

        // A still-valid JWT is not sufficient after the administrator loses the database role.
        var adminId = await ActorId(admin);
        db.UserRoles.RemoveRange(await db.UserRoles.Where(link => link.UserId == adminId).ToArrayAsync(Ct));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(emails, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(newsletters, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(email, emailInput, Ct)).StatusCode);
        Assert.Single(mock.GetSentEmails());
    }

    [Fact]
    public async Task SupportTicketOwnersAreIsolatedAndMessagesUseTheAuthenticatedActor()
    {
        const string url = "/api/tickets";
        var helper = new TestHelper(factory);
        using var guest = factory.CreateClient();
        using var owner = await helper.CreateClientWithPrivilegeAsync("activity_view");
        using var other = await helper.CreateClientWithPrivilegeAsync("participant_view");
        using var admin = await helper.CreateAdminClientAsync();
        var ownerId = await ActorId(owner);
        var otherId = await ActorId(other);
        var adminId = await ActorId(admin);
        // InMemory has no shared relational principal table; supply the test-only projection.
        using (var setup = factory.Services.CreateScope())
        {
            var users = setup.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var projection = setup.ServiceProvider.GetRequiredService<CommunicationsDbContext>();
            foreach (var user in await users.Users.AsNoTracking().ToArrayAsync(Ct))
                projection.Set<SupportUser>().Add(new SupportUser { Id = user.Id, Username = user.Username });
            await projection.SaveChangesAsync(Ct);
        }
        var mine = new CreateTicketDto("Mine", "Synthetic own support request");

        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await other.PostAsJsonAsync(url, mine with { UserId = ownerId }, Ct)).StatusCode);
        var ticketId = await CreateTicket(owner, mine);
        var otherTicketId = await CreateTicket(other, new CreateTicketDto("Other", "Synthetic other support request", otherId));
        Assert.Equal(ticketId, Assert.Single(await TicketIds(owner)));
        Assert.Equal(otherTicketId, Assert.Single(await TicketIds(other)));
        Assert.Equal(new[] { ticketId, otherTicketId }.Order(), (await TicketIds(admin)).Order());

        var messageUrl = $"{url}/{ticketId}/messages";
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.PostAsJsonAsync($"{url}/-1/messages", new AddTicketMessageDto("Missing ticket"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.PostAsJsonAsync(messageUrl, new AddTicketMessageDto("Outsider"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.PostAsJsonAsync(messageUrl, new AddTicketMessageDto("Spoofed", otherId), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admin.PostAsJsonAsync(messageUrl, new AddTicketMessageDto("Spoofed admin", ownerId), Ct)).StatusCode);
        (await owner.PostAsJsonAsync(messageUrl, new AddTicketMessageDto("Owner message"), Ct)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync(messageUrl, new AddTicketMessageDto("Admin reply", adminId), Ct)).EnsureSuccessStatusCode();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var communications = scope.ServiceProvider.GetRequiredService<CommunicationsDbContext>();
        var tickets = await communications.Tickets.AsNoTracking().ToArrayAsync(Ct);
        Assert.Equal(2, tickets.Length);
        var persistedTicket = Assert.Single(tickets, t => t.Id == ticketId);
        Assert.Equal(ownerId, persistedTicket.CreatedById);
        Assert.Equal(TicketStatus.Open, persistedTicket.Status);
        Assert.Equal(otherId, Assert.Single(tickets, t => t.Id == otherTicketId).CreatedById);
        var messages = await communications.TicketMessages.AsNoTracking().Where(m => m.TicketId == ticketId).ToArrayAsync(Ct);
        Assert.Equal(2, messages.Length);
        Assert.Equal(ownerId, Assert.Single(messages, m => m.Content == "Owner message").UserId);
        Assert.Equal(adminId, Assert.Single(messages, m => m.Content == "Admin reply").UserId);

        (await db.Users.SingleAsync(u => u.Id == ownerId, Ct)).IsActive = false;
        db.UserRoles.RemoveRange(await db.UserRoles.Where(link => link.UserId == adminId).ToArrayAsync(Ct));
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.PostAsJsonAsync(messageUrl, new AddTicketMessageDto("Inactive reply"), Ct)).StatusCode);
        Assert.Empty(await TicketIds(admin));
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PostAsJsonAsync(messageUrl, new AddTicketMessageDto("Former admin"), Ct)).StatusCode);
        Assert.Equal(2, await communications.TicketMessages.CountAsync(Ct));

        async Task<int> CreateTicket(HttpClient client, CreateTicketDto dto)
        {
            using var response = await client.PostAsJsonAsync(url, dto, Ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt32();
        }
        async Task<int[]> TicketIds(HttpClient client)
        {
            var response = await client.GetFromJsonAsync<JsonElement>(url, Ct);
            return response.EnumerateArray().Select(row => row.GetProperty("id").GetInt32()).ToArray();
        }
    }

    [Fact]
    public async Task MockHistoryIsBoundedAndLogsNeverContainSubmittedData()
    {
        var logger = new RecordingLogger();
        var service = new MockNotificationService(logger);
        const string marker = "synthetic-private-data";
        for (var i = 0; i < 101; i++)
        {
            await service.SendEmailAsync($"{marker}@example.invalid", marker, marker);
            await service.SendSmsAsync("+4500000000", marker);
        }
        Assert.Equal(100, service.GetSentEmails().Count);
        Assert.Equal(100, service.GetSentSms().Count);
        Assert.Equal(202, logger.Messages.Count);
        Assert.DoesNotContain(marker, string.Join(Environment.NewLine, logger.Messages));
        Assert.DoesNotContain("+4500000000", string.Join(Environment.NewLine, logger.Messages));
    }

    private static async Task<int> ActorId(HttpClient client)
    {
        var actor = await client.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct);
        return int.Parse(actor.GetProperty("userId").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class RecordingLogger : ILogger<MockNotificationService>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
