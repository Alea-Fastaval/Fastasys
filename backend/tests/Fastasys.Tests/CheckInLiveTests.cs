using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fastasys.Tests;

public sealed class CheckInLiveTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private const string Hub = "/api/live/check-ins";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnonymousAndPreviewSessionsCannotNegotiate()
    {
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync($"{Hub}/negotiate?negotiateVersion=1", null, Ct)).StatusCode);

        using var preview = await StaffAsync(factory, "participant_view");
        preview.Client.DefaultRequestHeaders.Add(AccessPreview.Header, "not-a-real-preview-ticket");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await preview.Client.PostAsync($"{Hub}/negotiate?negotiateVersion=1", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task CheckInAndUndoInvalidateOnlyTheSubscribedStaffProjectionAfterSave()
    {
        // This scenario changes the effective convention. Do not mutate the shared test
        // host's database, since other HTTP test classes depend on the default edition.
        var databaseName = Guid.NewGuid().ToString();
        await using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<FastasysDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<FastasysDbContext>>();
                services.AddDbContext<FastasysDbContext>((provider, options) =>
                    options.UseInMemoryDatabase(databaseName)
                        .AddInterceptors(provider.GetRequiredService<AmountPaidLogInterceptor>())
                );
            })
        );
        using var viewer = await StaffAsync(host, "participant_view");
        using var revoked = await StaffAsync(host, "participant_view");
        using var desk = await StaffAsync(host, "checkin_edit");
        var connection = await SubscribeAsync(viewer.Client);
        var revokedConnection = await SubscribeAsync(revoked.Client);
        int participantId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var revokedUser = await db.Users.SingleAsync(u => u.Id == revoked.Id, Ct);
            revokedUser.IsActive = false;
            var participant = new Participant { FirstName = "Synthetic live check-in" };
            db.Participants.Add(participant);
            await db.SaveChangesAsync(Ct);
            participantId = participant.Id;
        }

        var input = new CheckInInputDto(participantId.ToString());
        Assert.Equal(HttpStatusCode.OK, (await desk.Client.PostAsJsonAsync("/api/check-in", input, Ct)).StatusCode);
        await AssertInvalidationAsync(viewer.Client, connection);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            Assert.NotNull((await db.Participants.SingleAsync(p => p.Id == participantId, Ct)).CheckedInAt);
        }

        Assert.Equal(HttpStatusCode.Conflict, (await desk.Client.PostAsJsonAsync("/api/check-in", input, Ct)).StatusCode);
        await AssertNoInvalidationAsync(viewer.Client, connection);
        await AssertNoInvalidationAsync(revoked.Client, revokedConnection);

        // The rejected duplicate must not publish. Establish a fresh subscription for the next legitimate change.
        var nextConnection = await SubscribeAsync(viewer.Client);
        Assert.Equal(HttpStatusCode.OK, (await desk.Client.PostAsJsonAsync("/api/check-in/undo", input, Ct)).StatusCode);
        await AssertInvalidationAsync(viewer.Client, nextConnection);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            Assert.Null((await db.Participants.SingleAsync(p => p.Id == participantId, Ct)).CheckedInAt);
        }

        // The current deployment has one convention's records, but an existing subscription must not
        // carry over if its configured edition changes. Only a fresh authorized subscription sees the new edition.
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var settings = await db.SignupSettings.SingleOrDefaultAsync(Ct);
            if (settings is null)
            {
                settings = new SignupSettings();
                db.SignupSettings.Add(settings);
            }
            settings.DatesRevision++;
            settings.ConventionStart = new DateOnly(2028, 4, 12);
            await db.SaveChangesAsync(Ct);
        }
        var newEdition = await SubscribeAsync(viewer.Client);
        Assert.Equal(HttpStatusCode.OK, (await desk.Client.PostAsJsonAsync("/api/check-in", input, Ct)).StatusCode);
        await AssertInvalidationAsync(viewer.Client, newEdition);
        await AssertNoInvalidationAsync(viewer.Client, nextConnection);
    }

    // Exercise the real ASP.NET Core negotiated long-polling route without another test-only client package.
    // Record separator and message framing are the SignalR JSON hub protocol.
    private static async Task<string> SubscribeAsync(HttpClient client)
    {
        var negotiate = await client.PostAsync($"{Hub}/negotiate?negotiateVersion=1", null, Ct);
        negotiate.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await negotiate.Content.ReadAsStringAsync(Ct));
        var transports = document.RootElement.GetProperty("availableTransports");
        Assert.Equal("LongPolling", Assert.Single(transports.EnumerateArray()).GetProperty("transport").GetString());
        var url = $"{Hub}?id={Uri.EscapeDataString(document.RootElement.GetProperty("connectionToken").GetString()!)}";
        (await client.GetAsync(url, Ct)).EnsureSuccessStatusCode();
        using var handshake = new StringContent("{\"protocol\":\"json\",\"version\":1}\u001e", Encoding.UTF8, "text/plain");
        (await client.PostAsync(url, handshake, Ct)).EnsureSuccessStatusCode();
        Assert.Contains("{}", await PollAsync(client, url));
        using var subscribe = new StringContent("{\"type\":1,\"invocationId\":\"1\",\"target\":\"Subscribe\",\"arguments\":[]}\u001e", Encoding.UTF8, "text/plain");
        (await client.PostAsync(url, subscribe, Ct)).EnsureSuccessStatusCode();
        var response = await PollAsync(client, url);
        Assert.Contains("\"invocationId\":\"1\"", response);
        Assert.DoesNotContain("\"error\"", response);
        return url;
    }

    private static async Task<string> PollAsync(HttpClient client, string url)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var response = await client.GetAsync(url, timeout.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(timeout.Token);
    }

    private static async Task AssertInvalidationAsync(HttpClient client, string url)
    {
        var frames = (await PollAsync(client, url)).Split('\u001e', StringSplitOptions.RemoveEmptyEntries);
        var notification = Assert.Single(frames.Select(frame => JsonDocument.Parse(frame)), frame =>
            frame.RootElement.GetProperty("type").GetInt32() == 1);
        Assert.Equal("CheckInsChanged", notification.RootElement.GetProperty("target").GetString());
        Assert.Empty(notification.RootElement.GetProperty("arguments").EnumerateArray());
        notification.Dispose();
    }

    private static async Task AssertNoInvalidationAsync(HttpClient client, string url)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync(url, timeout.Token));
    }

    private static async Task<StaffClient> StaffAsync(WebApplicationFactory<Program> host, string privilege)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var username = $"live-{Guid.NewGuid():N}";
        var user = new User { Username = username, PasswordHash = BCrypt.Net.BCrypt.HashPassword("password"), IsActive = true };
        var role = new Role { Name = username };
        var existing = await db.Privileges.FirstOrDefaultAsync(p => p.Key == privilege, Ct);
        role.RolePrivileges.Add(new RolePrivilege { Privilege = existing ?? new Privilege { Key = privilege, Name = privilege } });
        user.UserRoles.Add(new UserRole { Role = role });
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var auth = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(new(username, "password"));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return new StaffClient(client, user.Id);
    }

    private sealed record StaffClient(HttpClient Client, int Id) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }
}
