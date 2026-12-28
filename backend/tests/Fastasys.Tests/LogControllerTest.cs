using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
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
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/log/operations", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync("/api/log/operations", Ct)).StatusCode);
        var operations = await diagnostics.GetFromJsonAsync<string[]>("/api/log/operations", Ct);
        Assert.NotNull(operations);
        Assert.Contains("Rooms.GetRoom", operations);
        Assert.DoesNotContain(operations, operation => operation.StartsWith("Log.", StringComparison.Ordinal));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await diagnostics.GetAsync("/api/log?operation=Rooms%2F123", Ct)).StatusCode
        );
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
            new LogEntry(4, "other"),
            new LogEntry(4, "Rooms.GetRoom · HTTP 500 · 2 ms") { ActorUserId = 99 },
            new LogEntry(4, "Rooms.GetRooms · HTTP 500 · 3 ms") { ActorUserId = 99 },
            new LogEntry(3, "Rooms.GetRoom · HTTP 404 · 4 ms") { ActorUserId = 99 },
            new LogEntry(4, "Rooms.GetRoom · HTTP 500 · 6 ms") { ActorUserId = 22 }
        );
        await db.SaveChangesAsync(Ct);

        var controller = new LogController(db);
        var page = await controller.GetLogs(2, 1, "sAVE", 4, ct: Ct);
        Assert.Equal(2, page.Total);
        Assert.Equal("saveB", Assert.Single(page.Items).Message);
        var byActor = await controller.GetLogs(logLevel: 4, actor: "#99", operation: "Rooms.GetRoom", ct: Ct);
        Assert.Equal(1, byActor.Total);
        Assert.Equal("Rooms.GetRoom · HTTP 500 · 2 ms", Assert.Single(byActor.Items).Message);
        Assert.Null(Assert.Single(byActor.Items).ActorName);
    }

    [PostgresFact]
    public async Task RollingBackAnOuterTransactionRollsBackItsAudit()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "17")], "test")),
        };
        http.SetEndpoint(
            new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(new AuditChangesAttribute()), "test")
        );
        await using (var db = new FastasysDbContext(database.Options, new HttpContextAccessor { HttpContext = http }))
        {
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
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using (var setup = new FastasysDbContext(database.Options))
        {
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
        using var administrator = host.CreateClient();
        using var anonymous = host.CreateClient();
        using var deletedUser = host.CreateClient();
        int actorId;
        int administratorId;
        int previewTargetId;
        int unresolvedId;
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
                PasswordHash = TestHelper.TestPasswordHash,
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

            var adminRole = await db.Roles.FirstOrDefaultAsync(value => value.Name == "Admin", Ct)
                ?? new Role { Name = "Admin" };
            var admin = new User { Username = "synthetic-preview-admin", PasswordHash = user.PasswordHash };
            admin.UserRoles.Add(new UserRole { Role = adminRole });
            var target = new User { Username = "synthetic-preview-target", PasswordHash = user.PasswordHash };
            target.UserRoles.Add(new UserRole { Role = role });
            var unresolved = new User { Username = "synthetic-deleted-account", PasswordHash = user.PasswordHash };
            unresolved.UserRoles.Add(new UserRole { Role = role });
            db.Users.AddRange(admin, target, unresolved);
            await db.SaveChangesAsync(Ct);
            administratorId = admin.Id;
            previewTargetId = target.Id;
            unresolvedId = unresolved.Id;
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var adminLogin = await auth.LoginAsync(new(admin.Username, "test-password"));
            var deletedLogin = await auth.LoginAsync(new(unresolved.Username, "test-password"));
            Assert.NotNull(adminLogin);
            Assert.NotNull(deletedLogin);
            administrator.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                adminLogin.Token
            );
            deletedUser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                deletedLogin.Token
            );
            db.Users.Remove(unresolved);
            await db.SaveChangesAsync(Ct);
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

        var updatedRoom = new RoomFieldsDto(privateMarker, "Gymnasiet", 12, privateMarker + "-updated");
        (await client.PutAsJsonAsync($"/api/rooms/{room.Id}", updatedRoom, Ct)).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync($"/api/rooms/{room.Id}", updatedRoom, Ct)).EnsureSuccessStatusCode();
        var updatedHistory = await client.GetFromJsonAsync<LogPage<AuditLogRow>>($"/api/log/audit?actor={actorId}", Ct);
        Assert.NotNull(updatedHistory);
        Assert.Equal(2, updatedHistory.Total);
        Assert.Equal(new[] { "capacity", "description" }, updatedHistory.Items[0].ChangedFields);
        Assert.Null(updatedHistory.Items[1].ChangedFields);
        Assert.DoesNotContain(privateMarker, await client.GetStringAsync("/api/log/audit", Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/log/audit", Ct)).StatusCode);

        int participantId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var participant = new Participant { FirstName = "Synthetic birth date test", BirthDate = new DateOnly(1996, 11, 12) };
            db.Participants.Add(participant);
            await db.SaveChangesAsync(Ct);
            participantId = participant.Id;
        }
        var birthdayUrl = $"/api/participants/{participantId}/fields/birthDate";
        (await administrator.PutAsJsonAsync(birthdayUrl, new { value = "1996-11-13" }, Ct)).EnsureSuccessStatusCode();
        (await administrator.PutAsJsonAsync(birthdayUrl, new { value = "1996-11-13" }, Ct)).EnsureSuccessStatusCode();
        (await administrator.PutAsJsonAsync($"/api/participants/{participantId}/fields/adminNote", new { value = privateMarker }, Ct)).EnsureSuccessStatusCode();
        var participantHistory = await client.GetFromJsonAsync<LogPage<AuditLogRow>>($"/api/log/audit?actor={administratorId}", Ct);
        Assert.NotNull(participantHistory);
        // The participant endpoint always writes UpdatedAt, so the existing coarse audit events still exist.
        // Neither the timestamp touch nor the unrelated private note may be displayed as a changed field.
        Assert.Equal(3, participantHistory.Total);
        Assert.Single(participantHistory.Items, item => item.ChangedFields?.SequenceEqual(["birthDate"]) == true);
        Assert.Equal(2, participantHistory.Items.Count(item => item.ChangedFields is null));
        var rawParticipantHistory = await client.GetStringAsync($"/api/log/audit?actor={administratorId}", Ct);
        Assert.DoesNotContain("1996-11-12", rawParticipantHistory);
        Assert.DoesNotContain("1996-11-13", rawParticipantHistory);
        Assert.DoesNotContain(privateMarker, rawParticipantHistory);
        var lastAuditId = participantHistory.Items.Max(item => item.Id);
        var combinedEdit = new UpdateParticipantDto
        {
            CategoryId = ParticipantCategory.ParticipantId,
            FirstName = "Synthetic birth date test",
            BirthDate = new DateOnly(1996, 11, 14),
            PreferredLanguage = PreferredLanguage.Danish,
            AmountPaid = 321,
        };
        (await administrator.PutAsJsonAsync($"/api/participants/{participantId}", combinedEdit, Ct)).EnsureSuccessStatusCode();
        var combinedHistory = await client.GetFromJsonAsync<LogPage<AuditLogRow>>($"/api/log/audit?actor={administratorId}", Ct);
        Assert.NotNull(combinedHistory);
        var newRows = combinedHistory.Items.Where(item => item.Id > lastAuditId).ToArray();
        Assert.Equal(2, newRows.Length);
        Assert.Equal(new[] { "birthDate" }, Assert.Single(newRows, item => item.TargetType == "participant").ChangedFields);
        Assert.Equal(new[] { "amountPaid" }, Assert.Single(newRows, item => item.TargetType == "participantPayment").ChangedFields);
        var rawCombinedHistory = await client.GetStringAsync($"/api/log/audit?actor={administratorId}", Ct);
        Assert.DoesNotContain("1996-11-14", rawCombinedHistory);
        using (var scope = host.Services.CreateScope())
        {
            var persisted = await scope.ServiceProvider.GetRequiredService<FastasysDbContext>().Participants
                .AsNoTracking().SingleAsync(item => item.Id == participantId, Ct);
            Assert.Equal(new DateOnly(1996, 11, 14), persisted.BirthDate);
            Assert.Equal(321, persisted.AmountPaid);
        }

        lastAuditId = newRows.Max(item => item.Id);
        (await administrator.PutAsJsonAsync($"/api/participants/{participantId}",
            combinedEdit with { IsAnnulled = true, BirthDate = new DateOnly(1996, 11, 15), AmountPaid = 322 }, Ct)).EnsureSuccessStatusCode();
        var statusHistory = await client.GetFromJsonAsync<LogPage<AuditLogRow>>($"/api/log/audit?actor={administratorId}", Ct);
        Assert.NotNull(statusHistory);
        var statusRows = statusHistory.Items.Where(item => item.Id > lastAuditId).ToArray();
        Assert.Equal(2, statusRows.Length);
        Assert.Equal("signupState", Assert.Single(statusRows, item => item.TargetType == "participant").Action);
        Assert.Equal(new[] { "birthDate" }, Assert.Single(statusRows, item => item.TargetType == "participant").ChangedFields);
        Assert.Equal(new[] { "amountPaid" }, Assert.Single(statusRows, item => item.TargetType == "participantPayment").ChangedFields);

        LogPage<DiagnosticLogRow>? diagnostics = null;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            diagnostics = await client.GetFromJsonAsync<LogPage<DiagnosticLogRow>>("/api/log?filter=HTTP%20400", Ct);
            if (diagnostics?.Total > 0)
                break;
            await Task.Delay(100, Ct);
        }
        Assert.NotNull(diagnostics);
        var recorded = Assert.Single(diagnostics.Items);
        Assert.Contains("Rooms.CreateRoom", recorded.Message);
        Assert.Equal(actorId, recorded.ActorUserId);
        Assert.Equal("synthetic-auditor", recorded.ActorName);
        foreach (
            var filter in new[]
            {
                "filter=Opret%20lokale&matchingEndpoints=Rooms.CreateRoom",
                "filter=Ugyldig%20anmodning&matchingStatuses=400",
                "actor=SYNTHETIC-AUDITOR&operation=Rooms.CreateRoom",
                $"actor=%23{actorId}&operation=Rooms.CreateRoom",
            }
        )
        {
            var translated = await client.GetFromJsonAsync<LogPage<DiagnosticLogRow>>($"/api/log?{filter}", Ct);
            Assert.NotNull(translated);
            Assert.Equal(1, translated.Total);
            Assert.Contains("Rooms.CreateRoom", Assert.Single(translated.Items).Message);
        }

        const string missingRoom = "/api/rooms/2147483647";
        using var start = await administrator.PostAsJsonAsync(
            $"/api/admin/access-preview/{previewTargetId}",
            new { },
            Ct
        );
        start.EnsureSuccessStatusCode();
        var ticket = (await start.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("ticket").GetString();
        Assert.NotNull(ticket);
        Assert.NotEmpty(ticket);
        administrator.DefaultRequestHeaders.Add(AccessPreview.Header, ticket);
        Assert.Equal(HttpStatusCode.NotFound, (await administrator.GetAsync(missingRoom, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await deletedUser.GetAsync(missingRoom, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(missingRoom, Ct)).StatusCode);

        LogPage<DiagnosticLogRow>? roomFailures = null;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            roomFailures = await client.GetFromJsonAsync<LogPage<DiagnosticLogRow>>(
                "/api/log?operation=Rooms.GetRoom&logLevel=3",
                Ct
            );
            if (roomFailures?.Total == 3)
                break;
            await Task.Delay(100, Ct);
        }
        Assert.NotNull(roomFailures);
        Assert.Equal(3, roomFailures.Total);
        Assert.Equal(2, roomFailures.Items.Count(entry => entry.ActorUserId == null));
        Assert.Equal(
            "synthetic-preview-admin",
            Assert.Single(roomFailures.Items, entry => entry.ActorUserId == administratorId).ActorName
        );
        Assert.DoesNotContain(roomFailures.Items, entry =>
            entry.ActorUserId == previewTargetId || entry.ActorUserId == unresolvedId
        );

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            db.Users.Remove(await db.Users.SingleAsync(user => user.Id == administratorId, Ct));
            await db.SaveChangesAsync(Ct);
        }
        var retained = await client.GetFromJsonAsync<LogPage<DiagnosticLogRow>>(
            $"/api/log?actor=%23{administratorId}&operation=Rooms.GetRoom",
            Ct
        );
        Assert.NotNull(retained);
        Assert.Null(Assert.Single(retained.Items).ActorName);
        Assert.Equal(administratorId, Assert.Single(retained.Items).ActorUserId);

        var rawDiagnostics = await client.GetStringAsync("/api/log", Ct);
        Assert.DoesNotContain(privateMarker, rawDiagnostics);
        Assert.DoesNotContain("Synthetic Auditor", rawDiagnostics);
        Assert.DoesNotContain("example.invalid", rawDiagnostics);
        Assert.DoesNotContain(ticket, rawDiagnostics);
    }
}
