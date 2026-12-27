using System.Net.Http.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Newsletters;
using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class CommunicationsHistoryTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExistingAuthenticatedMockHistoryAndNewsletterNeverDispatchExternalMessages()
    {
        const string emails = "/api/notifications/emails";
        const string email = "/api/notifications/email";
        const string sms = "/api/notifications/sms";
        const string newsletters = "/api/newsletters";
        const string recipient = "synthetic@example.invalid";
        const string phone = "+4500000000";
        using var guest = factory.CreateClient();
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_view");
        var mock = Assert.IsType<MockNotificationService>(factory.Services.GetRequiredService<IMockNotificationService>());
        var emailInput = new SendEmailDto(recipient, "Synthetic subject", "Synthetic body");
        var smsInput = new SendSmsDto(phone, "Synthetic message");

        using var anonymousEmail = await guest.PostAsJsonAsync(email, emailInput, Ct);
        using var anonymousSms = await guest.PostAsJsonAsync(sms, smsInput, Ct);
        using var anonymousHistory = await guest.GetAsync(emails, Ct);
        using var anonymousNewsletter = await guest.PostAsJsonAsync(newsletters, new CreateNewsletterDto("Test", "Test"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousEmail.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousSms.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousHistory.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousNewsletter.StatusCode);
        Assert.Empty(mock.GetSentEmails());
        Assert.Empty(mock.GetSentSms());

        using var sentEmail = await client.PostAsJsonAsync(email, emailInput, Ct);
        using var sentSms = await client.PostAsJsonAsync(sms, smsInput, Ct);
        sentEmail.EnsureSuccessStatusCode();
        sentSms.EnsureSuccessStatusCode();
        var emailHistory = Assert.Single((await client.GetFromJsonAsync<EmailMessage[]>(emails, Ct))!);
        Assert.Equal(recipient, emailHistory.RecipientEmail);
        Assert.Equal(emailInput.Body, emailHistory.Body);
        Assert.Equal(phone, Assert.Single((await client.GetFromJsonAsync<SmsMessage[]>(sms, Ct))!).PhoneNumber);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        db.Participants.Add(new Participant { FirstName = "Synthetic annulled", IsAnnulled = true });
        await db.SaveChangesAsync(Ct);
        var expectedCount = await db.Participants.CountAsync(Ct);
        using var newsletter = await client.PostAsJsonAsync(newsletters, new CreateNewsletterDto("Synthetic newsletter", "Synthetic body"), Ct);
        newsletter.EnsureSuccessStatusCode();
        var stored = (await newsletter.Content.ReadFromJsonAsync<Newsletter>(Ct))!;
        Assert.Equal(expectedCount, stored.RecipientCount);
        Assert.NotNull(stored.SentAt);
        Assert.Contains((await client.GetFromJsonAsync<Newsletter[]>(newsletters, Ct))!, item => item.Id == stored.Id);
        Assert.Single(mock.GetSentEmails());
        Assert.Single(mock.GetSentSms());
    }
}
