using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fastasys.Tests;

public class LogControllerTest(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AccessToOneLogDoesNotGrantAccessToTheOther()
    {
        var helper = new TestHelper(factory);
        using var anonymous = factory.CreateClient();
        using var diagnostics = await helper.CreateClientWithPrivilegeAsync("syslog_view");
        using var auditor = await helper.CreateClientWithPrivilegeAsync("audit_log_view");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/log", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await diagnostics.GetAsync("/api/log", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await diagnostics.GetAsync("/api/log/audit", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync("/api/log", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await auditor.GetAsync("/api/log/audit", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await diagnostics.GetAsync("/api/log?page=0", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await diagnostics.GetAsync("/api/log?pageSize=101", Ct)).StatusCode);
    }

    [Fact]
    public async Task DiagnosticsReturnNewestFirstWithFilteredTotal()
    {
        await using var db = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        db.LogEntries.AddRange(
            new LogEntry(3, "saveA"),
            new LogEntry(4, "saveB"),
            new LogEntry(4, "saveC"),
            new LogEntry(4, "other")
        );
        await db.SaveChangesAsync(Ct);

        var controller = new LogController(db);
        var page = await controller.GetLogs(2, 1, "sAVE", 4, ct: Ct);
        Assert.Equal(2, page.Total);
        Assert.Equal("saveB", Assert.Single(page.Items).Message);
    }

    [PostgresFact]
    public async Task RollingBackAnOuterTransactionRollsBackItsAudit()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "17")], "test")),
        };
        http.SetEndpoint(
            new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new AuditChangesAttribute()), "test")
        );
        await using (var db = new FastasysDbContext(database.Options, new HttpContextAccessor { HttpContext = http }))
        {
            await db.Database.MigrateAsync(Ct);
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            db.Rooms.Add(new Room { Name = "Synthetic rollback", Location = "Gymnasiet" });
            await db.SaveChangesAsync(Ct);
            Assert.Single(await db.AuditEntries.ToListAsync(Ct));
            await transaction.RollbackAsync(Ct);
        }
        await using var verification = new FastasysDbContext(database.Options);
        Assert.Empty(await verification.AuditEntries.ToListAsync(Ct));
        Assert.False(await verification.Rooms.AnyAsync(room => room.Name == "Synthetic rollback", Ct));
    }

    [PostgresFact]
    public async Task HostPersistsCommittedAuditAndSanitizedDiagnosticsOnPostgres()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using (var setup = new FastasysDbContext(database.Options))
        {
            await setup.Database.MigrateAsync(Ct);
            Assert.False(setup.Database.HasPendingModelChanges());
            Assert.Equal(
                2,
                await setup.Privileges.CountAsync(item => item.Key == "audit_log_view" || item.Key == "syslog_view", Ct)
            );
        }

        await using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<FastasysDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<FastasysDbContext>>();
                services.AddDbContext<FastasysDbContext>(options =>
                    options.UseNpgsql(
                        database.Options.Extensions.OfType<RelationalOptionsExtension>().Single().ConnectionString
                    )
                );
            })
        );
        using var client = host.CreateClient();
        int actorId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var role = new Role { Name = "Synthetic audit tester" };
            foreach (
                var right in await db
                    .Privileges.Where(item => new[] { "syslog_view", "audit_log_view", "room_edit" }.Contains(item.Key))
                    .ToListAsync(Ct)
            )
                role.RolePrivileges.Add(new RolePrivilege { Privilege = right });
            if (role.RolePrivileges.All(item => item.Privilege.Key != "room_edit"))
                role.RolePrivileges.Add(
                    new RolePrivilege
                    {
                        Privilege = new Privilege { Name = "Edit Room", Key = "room_edit" },
                    }
                );
            var user = new User
            {
                Username = "synthetic-auditor",
                FirstName = "Synthetic",
                LastName = "Auditor",
                Email = "synthetic-auditor@example.invalid",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("test-password"),
            };
            user.UserRoles.Add(new UserRole { Role = role });
            db.Users.Add(user);
            await db.SaveChangesAsync(Ct);
            actorId = user.Id;
            var login = await scope
                .ServiceProvider.GetRequiredService<IAuthService>()
                .LoginAsync(new("synthetic-auditor", "test-password"));
            Assert.NotNull(login);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        }

        const string privateMarker = "not-for-the-log";
        var saved = await client.PostAsJsonAsync(
            $"/api/rooms?private={privateMarker}",
            new RoomFieldsDto(privateMarker, "Gymnasiet", 10, privateMarker),
            Ct
        );
        saved.EnsureSuccessStatusCode();
        var room = await saved.Content.ReadFromJsonAsync<RoomDto>(Ct);
        Assert.NotNull(room);

        client.DefaultRequestHeaders.Add("X-Synthetic-Private", privateMarker);
        var invalid = await client.PostAsJsonAsync(
            $"/api/rooms?private={privateMarker}",
            new RoomFieldsDto("", "Gymnasiet", -1, privateMarker),
            Ct
        );
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var history = await client.GetFromJsonAsync<LogPage<AuditLogRow>>($"/api/log/audit?actor={actorId}", Ct);
        Assert.NotNull(history);
        Assert.Equal(1, history.Total);
        var change = Assert.Single(history.Items);
        Assert.Equal("synthetic-auditor", change.ActorName);
        Assert.Equal("Synthetic Auditor", change.ActorFullName);
        Assert.Equal(("room", room.Id.ToString(), "create"), (change.TargetType, change.TargetId, change.Action));
        Assert.DoesNotContain(privateMarker, await client.GetStringAsync("/api/log/audit", Ct));

        var shownTime = TimeZoneInfo
            .ConvertTimeBySystemTimeZoneId(change.OccurredAtUtc, "Europe/Copenhagen")
            .ToString("dd/MM/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        var searches = new[]
        {
            "search=SYNTHETIC-AUDITOR",
            "search=Synthetic%20Auditor",
            "search=Synthetic%20Auditor%20%28synthetic-auditor%29",
            $"search=%23{room.Id}",
            "search=Oprettet&matchingActions=create",
            $"search=Lokale%20%23{room.Id}&matchingTargets=room&labeledTargetId={room.Id}",
            $"search={Uri.EscapeDataString(shownTime)}&timeZone=Europe%2FCopenhagen",
        };
        foreach (var filter in searches)
        {
            var match = await client.GetFromJsonAsync<LogPage<AuditLogRow>>($"/api/log/audit?{filter}&pageSize=1", Ct);
            Assert.NotNull(match);
            Assert.Equal(1, match.Total);
            Assert.Equal(change.Id, Assert.Single(match.Items).Id);
        }

        var hiddenMatch = await client.GetFromJsonAsync<LogPage<AuditLogRow>>(
            $"/api/log/audit?search={privateMarker}",
            Ct
        );
        Assert.NotNull(hiddenMatch);
        Assert.Empty(hiddenMatch.Items);
        Assert.Equal(0, hiddenMatch.Total);

        LogPage<LogEntry>? diagnostics = null;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            diagnostics = await client.GetFromJsonAsync<LogPage<LogEntry>>("/api/log?filter=HTTP%20400", Ct);
            if (diagnostics?.Total > 0)
                break;
            await Task.Delay(100, Ct);
        }
        Assert.NotNull(diagnostics);
        Assert.Contains("Rooms.CreateRoom", Assert.Single(diagnostics.Items).Message);
        foreach (
            var filter in new[]
            {
                "filter=Opret%20lokale&matchingEndpoints=Rooms.CreateRoom",
                "filter=Ugyldig%20anmodning&matchingStatuses=400",
            }
        )
        {
            var translated = await client.GetFromJsonAsync<LogPage<LogEntry>>($"/api/log?{filter}", Ct);
            Assert.NotNull(translated);
            Assert.Equal(1, translated.Total);
            Assert.Contains("Rooms.CreateRoom", Assert.Single(translated.Items).Message);
        }

        Assert.DoesNotContain(privateMarker, await client.GetStringAsync("/api/log", Ct));
    }
}
