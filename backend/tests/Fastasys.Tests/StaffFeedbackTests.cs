using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.Modules.Communications.Contracts;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fastasys.Tests;

public sealed class StaffFeedbackTests : IAsyncDisposable
{
    private readonly TestWebApplicationFactory factory = new();
    public ValueTask DisposeAsync() => factory.DisposeAsync();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StaffCanSendCategorizedFeedbackWithAuthoritativeAccountNameToFixedRecipient()
    {
        var transport = new MemoryTransport();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IImmediateMailTransport>();
            services.AddSingleton<IImmediateMailTransport>(transport);
        }));
        using var anonymous = host.CreateClient();
        using var unauthorized = await anonymous.PostAsJsonAsync("/api/feedback",
            new StaffFeedbackRequest("Feedback", ["feature"]), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(0, transport.Attempts);

        using var staff = await new TestHelper(host).CreateClientWithPrivilegeAsync([]);
        var session = await staff.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct);
        var userId = int.Parse(session.GetProperty("userId").GetString()!);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var account = await db.Users.SingleAsync(u => u.Id == userId, Ct);
            account.FirstName = "Test";
            account.LastName = "Organizer";
            await db.SaveChangesAsync(Ct);
        }
        using var invalid = await staff.PostAsJsonAsync("/api/feedback",
            new StaffFeedbackRequest("Feedback", ["bug\r\nBcc: other@example.invalid"]), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(0, transport.Attempts);

        using var sent = await staff.PostAsJsonAsync("/api/feedback",
            new
            {
                name = "Impostor",
                message = "Synthetic feedback",
                categories = new[] { "bug", "feature" },
                recipient = "attacker@example.invalid",
                subject = "Custom subject"
            }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        Assert.Equal("it@fastaval.dk", transport.Recipient);
        Assert.Equal("[FastaSys] Feature request / Bug report", transport.Subject);
        Assert.Equal("Categories: Feature request / Bug report\nName: Test Organizer\n\nSynthetic feedback", transport.Body);
        Assert.Equal(1, transport.Attempts);

        using var named = await staff.PostAsJsonAsync("/api/feedback", new StaffFeedbackRequest("X", []), Ct);
        Assert.Equal(HttpStatusCode.NoContent, named.StatusCode);
        Assert.Equal("[FastaSys] General feedback", transport.Subject);
        Assert.Equal("Categories: General feedback\nName: Test Organizer\n\nX", transport.Body);
        using var limited = await staff.PostAsJsonAsync("/api/feedback", new StaffFeedbackRequest("Again", []), Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(2, transport.Attempts);

        using var otherStaff = await new TestHelper(host).CreateClientWithPrivilegeAsync([]);
        using var separate = await otherStaff.PostAsJsonAsync("/api/feedback", new StaffFeedbackRequest("Another staff member", []), Ct);
        Assert.Equal(HttpStatusCode.NoContent, separate.StatusCode);
        var otherSession = await otherStaff.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct);
        Assert.Contains($"Name: {otherSession.GetProperty("username").GetString()}", transport.Body);
    }

    [Fact]
    public async Task InvalidOrUnavailableFeedbackNeverReturnsSuccess()
    {
        var transport = new MemoryTransport { Delivered = false };
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IImmediateMailTransport>();
            services.AddSingleton<IImmediateMailTransport>(transport);
        }));
        using var staff = await new TestHelper(host).CreateClientWithPrivilegeAsync([]);
        using var blank = await staff.PostAsJsonAsync("/api/feedback", new StaffFeedbackRequest(" ", []), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        Assert.Equal(0, transport.Attempts);
        using var oversized = await staff.PostAsJsonAsync("/api/feedback", new StaffFeedbackRequest(new string('x', 5001), []), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
        Assert.Equal(0, transport.Attempts);
        using var failed = await staff.PostAsJsonAsync("/api/feedback", new StaffFeedbackRequest("Synthetic feedback", []), Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal(1, transport.Attempts);
    }

    private sealed class MemoryTransport : IImmediateMailTransport
    {
        public bool IsConfigured => true;
        public bool Delivered { get; init; } = true;
        public int Attempts { get; private set; }
        public string? Recipient { get; private set; }
        public string? Subject { get; private set; }
        public string? Body { get; private set; }

        public Task<bool> SendAsync(string recipient, string subject, string body, CancellationToken ct)
        {
            Attempts++;
            Recipient = recipient;
            Subject = subject;
            Body = body;
            return Task.FromResult(Delivered);
        }
    }
}
