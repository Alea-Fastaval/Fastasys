using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Security;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Fastasys.Tests;

public sealed class ParticipantListProjectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task DefaultListUsesScalarProjectionAndPreservesSearchAndAccess()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var privilege = await db.Privileges.SingleAsync(p => p.Key == "participant_view", Ct);
        var role = new Role { Name = "Synthetic list viewer" };
        role.RolePrivileges.Add(new RolePrivilege { Privilege = privilege });
        const string password = "disposable-list-viewer";
        var user = new User { Username = "synthetic-list-viewer", PasswordHash = TestHelper.GetSeedPasswordHash(password) };
        user.UserRoles.Add(new UserRole { Role = role });
        var adminRole = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Admin", Ct) ?? new Role { Name = "Admin" };
        var admin = new User { Username = "synthetic-list-admin", PasswordHash = user.PasswordHash };
        admin.UserRoles.Add(new UserRole { Role = adminRole });

        var ticket = new TicketType { Name = "Synthetic entry", Day = new DateOnly(2027, 3, 24), Kind = TicketKind.Entrance };
        var first = new Participant { Id = 12, FirstName = "Anna", LastName = "Example", Nickname = "A", Email = "anna@example.invalid", PhoneNumber = "12345678", AdminNote = "Private note" };
        first.Tickets.Add(new ParticipantTicket { TicketType = ticket });
        first.HeroAvailability.Add(new ParticipantHeroAvailability { Date = ticket.Day, Period = HeroPeriod.Morning });
        first.HeroAvailability.Add(new ParticipantHeroAvailability { Date = ticket.Day, Period = HeroPeriod.Afternoon });
        var second = new Participant { Id = 5, FirstName = "Bo", LastName = "Example" };
        db.AddRange(first, second, user, admin);
        await db.SaveChangesAsync(Ct);
        var category = await db.ParticipantCategories.Where(c => c.Id == first.CategoryId).Select(c => c.Name).SingleAsync(Ct);

        var commands = new QueryCapture();
        await using var app = new Host(db.Database.GetConnectionString()!, commands);
        using var client = app.CreateClient();
        var columns = new[] { "category", "email", "nickname", "phoneNumber" };
        var request = new { steps = Array.Empty<object>(), columns };
        using (var anonymous = await client.PostAsJsonAsync("/api/participants/search", request, Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.False(anonymous.Headers.Contains("Server-Timing"));
        }
        using var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new { username = user.Username, password }, Ct);
        loginResponse.EnsureSuccessStatusCode();
        var login = await loginResponse.Content.ReadFromJsonAsync<JsonElement>(Ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());

        commands.Sql.Clear();
        using var list = await client.PostAsJsonAsync("/api/participants/search", request, Ct);
        list.EnsureSuccessStatusCode();
        var sql = Assert.Single(commands.Sql, command => command.Contains("FROM participants", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("participant_tickets", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("participant_hero_availability", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PasswordHash", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AdminNote", sql, StringComparison.OrdinalIgnoreCase);
        var timing = Assert.Single(list.Headers.GetValues("Server-Timing"));
        Assert.StartsWith("app;dur=", timing);
        Assert.True(double.TryParse(timing["app;dur=".Length..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var elapsed) && elapsed >= 0);
        var json = await list.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("directId").ValueKind);
        var rows = json.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Equal(new[] { 5, 12 }, rows.Select(r => r.GetProperty("id").GetInt32()));
        Assert.Equal("Anna Example", rows[1].GetProperty("name").GetString());
        var values = rows[1].GetProperty("values");
        Assert.Equal(columns, values.EnumerateObject().Select(p => p.Name));
        Assert.Equal(category, values.GetProperty("category").GetString());
        Assert.Equal("anna@example.invalid", values.GetProperty("email").GetString());
        Assert.Equal("A", values.GetProperty("nickname").GetString());
        Assert.Equal("12345678", values.GetProperty("phoneNumber").GetString());

        using var selected = await client.PostAsJsonAsync("/api/participants/search", new { steps = Array.Empty<object>(), columns = new[] { "nickname", "nickname" } }, Ct);
        selected.EnsureSuccessStatusCode();
        var selectedJson = await selected.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("nickname", Assert.Single(selectedJson.GetProperty("rows")[1].GetProperty("values").EnumerateObject()).Name);
        using var advanced = await client.PostAsJsonAsync("/api/participants/search", new { steps = new[] { new { criteria = new { firstName = "Anna" } } }, columns = new[] { "hasHeroSignup" } }, Ct);
        advanced.EnsureSuccessStatusCode();
        var match = Assert.Single((await advanced.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rows").EnumerateArray());
        Assert.Equal(12, match.GetProperty("id").GetInt32());
        Assert.True(match.GetProperty("values").GetProperty("hasHeroSignup").GetBoolean());
        using var notes = await client.PostAsJsonAsync("/api/participants/search", new { steps = Array.Empty<object>(), columns = new[] { "adminNote" } }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, notes.StatusCode);
        using var summary = await client.GetAsync("/api/participants", Ct);
        summary.EnsureSuccessStatusCode();
        Assert.False(summary.Headers.Contains("Server-Timing"));

        using var previewClient = app.CreateClient();
        using var adminLogin = await previewClient.PostAsJsonAsync("/api/auth/login", new { username = admin.Username, password }, Ct);
        adminLogin.EnsureSuccessStatusCode();
        var adminAuth = await adminLogin.Content.ReadFromJsonAsync<JsonElement>(Ct);
        previewClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.GetProperty("token").GetString());
        using var grant = await previewClient.PostAsJsonAsync($"/api/admin/access-preview/{user.Id}", new { }, Ct);
        grant.EnsureSuccessStatusCode();
        var preview = await grant.Content.ReadFromJsonAsync<JsonElement>(Ct);
        previewClient.DefaultRequestHeaders.Add(AccessPreview.Header, preview.GetProperty("ticket").GetString());
        using var previewList = await previewClient.PostAsJsonAsync("/api/participants/search", request, Ct);
        previewList.EnsureSuccessStatusCode();
        Assert.StartsWith("app;dur=", Assert.Single(previewList.Headers.GetValues("Server-Timing")));
        Assert.Equal(json.GetRawText(), (await previewList.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetRawText());
    }

    private sealed class Host(string connectionString, QueryCapture commands) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Acceptance");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.ConfigureTestServices(services =>
                services.AddDbContext<FastasysDbContext>(options => options.AddInterceptors(commands)));
        }
    }

    private sealed class QueryCapture : DbCommandInterceptor
    {
        public ConcurrentQueue<string> Sql { get; } = new();

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            Sql.Enqueue(command.CommandText);
            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }
    }
}
