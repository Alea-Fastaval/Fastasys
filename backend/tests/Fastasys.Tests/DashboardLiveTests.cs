using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ParticipantsDbContext = Fastasys.Modules.Participants.Persistence.ParticipantsDbContext;
using FoodDbContext = Fastasys.Modules.Food.Persistence.FoodDbContext;
using WearDbContext = Fastasys.Modules.Wear.Persistence.WearDbContext;
using SignupDbContext = Fastasys.Modules.Signup.Persistence.SignupDbContext;
using Npgsql;

namespace Fastasys.Tests;

public sealed class DashboardLiveTests
{
    private const string TicketUrl = "/api/dashboard/live-ticket";
    private const string HubUrl = "/api/live/dashboard";
    private const string TrustedOrigin = "https://fastasys.fastaval.dk";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TicketRequiresBearerAndTrustedOriginAndIsNotAnApiCredential()
    {
        await using var host = new TestWebApplicationFactory();
        using var anonymous = host.CreateClient();
        var key = Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(TicketUrl, new { key }, Ct)).StatusCode);

        using var staff = await new TestHelper(host).CreateClientWithPrivilegeAsync([]);
        staff.DefaultRequestHeaders.Add("Origin", "https://untrusted.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync(TicketUrl, new { key }, Ct)).StatusCode);
        staff.DefaultRequestHeaders.Remove("Origin");
        var cookie = await IssueAsync(staff, key);
        var secondKey = Guid.NewGuid().ToString("N");
        var secondCookie = await IssueAsync(staff, secondKey);

        using var hubClient = host.CreateClient();
        hubClient.DefaultRequestHeaders.Add("Cookie", $"{cookie}; {secondCookie}");
        hubClient.DefaultRequestHeaders.Add("Origin", TrustedOrigin);
        Assert.Equal(HttpStatusCode.Unauthorized, (await hubClient.GetAsync("/api/dashboard", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await hubClient.PostAsync($"{HubUrl}/negotiate?key={Guid.NewGuid():N}&negotiateVersion=1", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await hubClient.PostAsync($"{HubUrl}/negotiate?key={key}&negotiateVersion=1", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await hubClient.PostAsync($"{HubUrl}/negotiate?key={secondKey}&negotiateVersion=1", null, Ct)).StatusCode);
        using (var release = await hubClient.PostAsync($"{HubUrl}/release?key={key}", null, Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, release.StatusCode);
            Assert.Contains("expires=", Assert.Single(release.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
        }
        hubClient.DefaultRequestHeaders.Remove("Origin");
        hubClient.DefaultRequestHeaders.Add("Origin", "https://untrusted.example");
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await hubClient.PostAsync($"{HubUrl}/negotiate?key={key}&negotiateVersion=1", null, Ct)).StatusCode);

        hubClient.DefaultRequestHeaders.Remove("Origin");
        using (var upgrade = new HttpRequestMessage(HttpMethod.Get, $"{HubUrl}?key={secondKey}"))
        {
            upgrade.Headers.TryAddWithoutValidation("Upgrade", "websocket");
            using var denied = await hubClient.SendAsync(upgrade, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }

        staff.DefaultRequestHeaders.Add("X-Fastasys-Access-Preview", "not-a-real-ticket");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync(TicketUrl, new { key }, Ct)).StatusCode);
        staff.DefaultRequestHeaders.Remove("X-Fastasys-Access-Preview");
        using var me = System.Text.Json.JsonDocument.Parse(await staff.GetStringAsync("/api/auth/me", Ct));
        var id = int.Parse(me.RootElement.GetProperty("userId").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var account = await db.Users.SingleAsync(user => user.Id == id, Ct);
            account.IsActive = false;
            await db.SaveChangesAsync(Ct);
        }
        hubClient.DefaultRequestHeaders.Add("Origin", TrustedOrigin);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await hubClient.PostAsync($"{HubUrl}/negotiate?key={secondKey}&negotiateVersion=1", null, Ct)).StatusCode);
    }

    [PostgresFact]
    public async Task OwnerMigrationsRemoveAndRestoreOnlyDashboardTriggers()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var participants = new ParticipantsDbContext(database.ParticipantsOptions);
        await using var food = new FoodDbContext(database.FoodOptions);
        await using var wear = new WearDbContext(database.WearOptions);
        await using var signup = new SignupDbContext(database.SignupOptions);
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(Ct);

        Assert.Equal(9L, await CountTriggersAsync());
        await signup.GetService<IMigrator>().MigrateAsync("20270101160000_AddSignupReviewContext", Ct);
        await wear.GetService<IMigrator>().MigrateAsync("20261228171934_AdoptExistingWear", Ct);
        await food.GetService<IMigrator>().MigrateAsync("20270101160000_AddFoodSignupPublicationAndDescriptions", Ct);
        await participants.GetService<IMigrator>().MigrateAsync("20270102120000_AddParticipantSignupAccess", Ct);
        Assert.Equal(0L, await CountTriggersAsync());

        await participants.Database.MigrateAsync(Ct);
        await food.Database.MigrateAsync(Ct);
        await wear.Database.MigrateAsync(Ct);
        await signup.Database.MigrateAsync(Ct);
        Assert.Equal(9L, await CountTriggersAsync());

        async Task<long> CountTriggersAsync()
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM pg_trigger WHERE tgname='fastasys_dashboard_changed' AND NOT tgisinternal", connection);
            return (long)(await command.ExecuteScalarAsync(Ct))!;
        }
    }

    [PostgresFact]
    public async Task EveryProjectionSourceHasTransactionalNotificationsAndRollbackDoesNotPublish()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var listener = new NpgsqlConnection(database.ConnectionString);
        await listener.OpenAsync(Ct);
        var received = 0;
        listener.Notification += (_, args) =>
        {
            Assert.Equal("fastasys_dashboard_changed", args.Channel);
            Assert.Equal("", args.Payload);
            received++;
        };
        await using (var listen = new NpgsqlCommand("LISTEN fastasys_dashboard_changed", listener))
            await listen.ExecuteNonQueryAsync(Ct);

        await using var writer = new NpgsqlConnection(database.ConnectionString);
        await writer.OpenAsync(Ct);
        var expected = new[]
        {
            "FoodHandouts", "FoodTypes", "ParticipantFoods", "participant_categories", "participant_wear_orders",
            "participants", "signup_settings", "wear_prices", "wear_types"
        };
        await using (var inspect = new NpgsqlCommand("""
            SELECT c.relname FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid
            WHERE t.tgname='fastasys_dashboard_changed' AND NOT t.tgisinternal
            """, writer))
        {
            var actual = new List<string>();
            await using var reader = await inspect.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct)) actual.Add(reader.GetString(0));
            Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
        }

        // Each source issues the same fixed payload for a committed statement. No scanned rows or identifiers
        // are included. The test database alone is disposable; no production database is touched.
        foreach (var table in expected)
        {
            await using var change = new NpgsqlCommand($"DELETE FROM \"{table}\" WHERE FALSE", writer);
            await change.ExecuteNonQueryAsync(Ct);
            Assert.True(await listener.WaitAsync(2000, Ct));
        }
        Assert.Equal(expected.Length, received);

        await using var db = new FastasysDbContext(database.Options);
        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            db.Participants.Add(new Participant { FirstName = "Rollback dashboard fixture" });
            await db.SaveChangesAsync(Ct);
            Assert.False(await listener.WaitAsync(100, Ct));
            await transaction.RollbackAsync(Ct);
        }
        Assert.False(await listener.WaitAsync(100, Ct));
        db.ChangeTracker.Clear();
        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            db.Participants.Add(new Participant { FirstName = "Committed dashboard fixture" });
            await db.SaveChangesAsync(Ct);
            db.Participants.Add(new Participant { FirstName = "Second committed fixture" });
            await db.SaveChangesAsync(Ct);
            Assert.False(await listener.WaitAsync(100, Ct));
            await transaction.CommitAsync(Ct);
        }
        Assert.True(await listener.WaitAsync(2000, Ct));
        Assert.Equal(expected.Length + 1, received); // Equal notifications in one transaction are folded by PostgreSQL.
    }

    [PostgresFact]
    public async Task TwoActualWebSocketHostsObserveCommittedSignupAndAuthoritativeSnapshot()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var host = new PostgresWebApplicationFactory(database.ConnectionString);
        using var one = await new TestHelper(host).CreateClientWithPrivilegeAsync([]);
        await using var host2 = new PostgresWebApplicationFactory(database.ConnectionString);
        using var two = await new TestHelper(host2).CreateClientWithPrivilegeAsync([]);
        var key1 = Guid.NewGuid().ToString("N");
        var key2 = Guid.NewGuid().ToString("N");
        var cookie1 = await IssueAsync(one, key1);
        var cookie2 = await IssueAsync(two, key2);
        var before = await one.GetFromJsonAsync<DashboardDto>("/api/dashboard", Ct);

        await Task.Delay(750, Ct); // Let the listener's initial recovery hint settle before subscribing.
        using var first = await ConnectAsync(host, key1, cookie1);
        using var second = await ConnectAsync(host2, key2, cookie2);
        await SubscribeAsync(first);
        await SubscribeAsync(second);

        await using (var db = new FastasysDbContext(database.Options))
        {
            db.Participants.Add(new Participant { FirstName = "Synthetic live dashboard", SignedUpAt = DateTime.UtcNow.AddMinutes(-1) });
            await db.SaveChangesAsync(Ct);
        }
        await ReceiveUntilAsync(first, "\"target\":\"DashboardChanged\"");
        await ReceiveUntilAsync(second, "\"target\":\"DashboardChanged\"");
        var after = await two.GetFromJsonAsync<DashboardDto>("/api/dashboard", Ct);
        Assert.Equal(before!.Registrations.Total + 1, after!.Registrations.Total);

        async Task<WebSocket> ConnectAsync(PostgresWebApplicationFactory target, string key, string cookie)
        {
            var client = target.Server.CreateWebSocketClient();
            client.ConfigureRequest = context =>
            {
                context.Headers["Origin"] = TrustedOrigin;
                context.Headers["Cookie"] = cookie;
            };
            return await client.ConnectAsync(new Uri($"ws://localhost{HubUrl}?key={key}"), Ct);
        }
    }

    private static async Task<string> IssueAsync(HttpClient client, string key)
    {
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", TrustedOrigin);
        using var response = await client.PostAsJsonAsync(TicketUrl, new { key }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"path={HubUrl}", cookie, StringComparison.OrdinalIgnoreCase);
        return cookie.Split(';')[0];
    }

    private static async Task SubscribeAsync(WebSocket socket)
    {
        await SendAsync(socket, "{\"protocol\":\"json\",\"version\":1}");
        await ReceiveUntilAsync(socket, "{}");
        // LISTEN is established asynchronously by the application host. Do not mistake a connected
        // socket for a ready source; await an affirmative Subscribe result.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await SendAsync(socket, $"{{\"type\":1,\"invocationId\":\"{attempt}\",\"target\":\"Subscribe\",\"arguments\":[]}}");
            var response = await ReceiveUntilAsync(socket, $"\"invocationId\":\"{attempt}\"");
            if (response.Contains("\"result\":true", StringComparison.Ordinal)) return;
            await Task.Delay(100, Ct);
        }
        Assert.Fail("Dashboard listener never became ready.");
    }

    private static Task SendAsync(WebSocket socket, string frame) =>
        socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(frame + '\u001e')), WebSocketMessageType.Text, true, Ct);

    private static async Task<string> ReceiveUntilAsync(WebSocket socket, string marker)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var buffer = new byte[4096];
        while (true)
        {
            var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            var frame = Encoding.UTF8.GetString(buffer, 0, result.Count);
            if (frame.Contains(marker, StringComparison.Ordinal)) return frame;
        }
    }
}
