using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Fastasys.ApiService;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Activities.Programme;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Fastasys.Tests;

public sealed class ProgrammePublicationTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private const string Path = "/api/programme/v1/activities";
    private const string Issuer = "https://keycloak.example.invalid/realms/test";
    private const string Audience = "fastasys-programme";
    private const string ClientId = "wordpress-test";
    private const string Subject = "test-service-account";

    [PostgresFact]
    public async Task KeycloakServiceIdentityRequiresCorrectSignatureIssuerAudienceAccountScopeAndLifetime()
    {
        var ct = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        using var wrong = RSA.Create(2048);
        using var host = EnabledHost(key);
        using var client = host.CreateClient();
        using var disabled = fixture.Factory.CreateClient();
        using var staff = await new TestHelper(host).CreateClientWithPrivilegeAsync("activity_edit");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync(Path, ct)).StatusCode);
        disabled.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key));
        Assert.Equal(HttpStatusCode.Unauthorized, (await disabled.GetAsync(Path, ct)).StatusCode);

        foreach (var token in new[]
        {
            Token(wrong), Token(key, issuer: Issuer + "/bad"), Token(key, audience: Audience + "/"),
            Token(key, client: "other-client"), Token(key, subject: "ordinary-user"),
            Token(key, lifetimeSeconds: 301), Token(key, tokenType: "ID"), Token(key, expired: true)
        })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Path, ct)).StatusCode);
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, scope: "programme:read:all"));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Path, ct)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, scope: "openid programme:read"));
        var result = await client.GetAsync(Path, ct);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.True(result.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/activities", ct)).StatusCode);
    }

    [PostgresFact]
    public async Task IndependentVisibilityIsExplicitForProgrammeAndPreservesOrdinarySignupAndEdits()
    {
        var ct = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        using var host = EnabledHost(key);
        using var reader = host.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key));
        var helper = new TestHelper(host);
        using var editor = await helper.CreateClientWithPrivilegeAsync("activity_edit");
        using var publisherOnly = await helper.CreateClientWithPrivilegeAsync("programme_publish");
        using var publisher = await helper.CreateClientWithPrivilegeAsync(["programme_publish", "activity_edit"]);
        using var scoped = await helper.CreateClientWithPrivilegeAsync(["programme_publish", "activity_junior_manage"]);
        using var visitor = host.CreateClient();
        var activities = new List<Activity>();
        int bothRunId, signupOnlyRunId, programmeOnlyRunId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            foreach (var type in new[] { ActivityType.Scenario, ActivityType.Quest, ActivityType.BoardGame, ActivityType.Junior, ActivityType.System })
            {
                var a = new Activity
                {
                    Title = $"DA-{type}",
                    TitleEnglish = $"EN-{type}",
                    TeaserDanish = "kort",
                    TeaserEnglish = "short",
                    DescriptionDanish = "Lang dansk",
                    DescriptionEnglish = "Long English",
                    Author = "Public credit",
                    Note = "SECRET-NOTE",
                    Type = type,
                    CanSignUp = true,
                    WordPressId = 987654,
                    Price = 85,
                    MaxSignups = 91
                };
                db.Activities.Add(a);
                activities.Add(a);
            }
            await db.SaveChangesAsync(ct);
            var start = new DateTime(2027, 3, 25, 10, 0, 0, DateTimeKind.Utc);
            var both = new Schedule
            {
                ActivityId = activities[0].Id,
                StartTime = start,
                EndTime = start.AddHours(1),
                BriefingStartTime = start.AddHours(-1),
                AdditionalBlocks = [new ScheduleBlock { StartTime = start.AddHours(2), EndTime = start.AddHours(3) }]
            };
            var signupOnly = new Schedule
            {
                ActivityId = activities[0].Id,
                StartTime = start.AddHours(4),
                EndTime = start.AddHours(5),
                Visibility = new ScheduleVisibility { ShowInSignup = true, ShowInProgramme = false }
            };
            var programmeOnly = new Schedule
            {
                ActivityId = activities[0].Id,
                StartTime = start.AddHours(6),
                EndTime = start.AddHours(7),
                Visibility = new ScheduleVisibility { ShowInSignup = false, ShowInProgramme = true }
            };
            db.Schedules.AddRange(both, signupOnly, programmeOnly,
                new Schedule { ActivityId = activities[0].Id, StartTime = start.AddYears(-1), EndTime = start.AddYears(-1).AddHours(1) },
                new Schedule { ActivityId = activities[0].Id, StartTime = start.AddHours(8), EndTime = start.AddHours(9), CancelledAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ct);
            (bothRunId, signupOnlyRunId, programmeOnlyRunId) = (both.Id, signupOnly.Id, programmeOnly.Id);
        }
        var scenario = activities[0].Id;
        string Staff(int id) => $"/api/activities/{id}";
        Fastasys.ApiService.Modules.Activities.Catalog.UpdateActivityDto Fields(Activity a, bool? show = null, bool hidden = false, int year = 2027) =>
            new()
            {
                Title = a.Title,
                TitleEnglish = a.TitleEnglish,
                Type = a.Type,
                DescriptionDanish = a.DescriptionDanish,
                DescriptionEnglish = a.DescriptionEnglish,
                Author = a.Author,
                Note = a.Note,
                Price = a.Price,
                MaxSignups = a.MaxSignups,
                WordPressId = a.WordPressId,
                CanSignUp = true,
                IsHidden = hidden,
                ProgrammeVisible = show,
                ProgrammeYear = show.HasValue ? year : null
            };

        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);
        Assert.Contains("DA-Scenario", await visitor.GetStringAsync("/api/signup/activities", ct));
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PutAsJsonAsync(Staff(scenario), Fields(activities[0], true), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await publisherOnly.PutAsJsonAsync(Staff(scenario), Fields(activities[0], true), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.PutAsJsonAsync(Staff(scenario), Fields(activities[0], true), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await reader.PutAsJsonAsync(Staff(scenario), Fields(activities[0], true), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await publisher.PutAsJsonAsync(Staff(scenario), Fields(activities[0], true, year: 2026), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await publisher.PutAsJsonAsync(Staff(activities[4].Id), Fields(activities[4], true), ct)).StatusCode);

        foreach (var activity in activities.Take(4))
            (await publisher.PutAsJsonAsync(Staff(activity.Id), Fields(activity, true), ct)).EnsureSuccessStatusCode();
        using var list = JsonDocument.Parse(await reader.GetStringAsync(Path + "?limit=2", ct));
        Assert.Equal(2027, list.RootElement.GetProperty("festivalYear").GetInt32());
        Assert.Equal(2, list.RootElement.GetProperty("activities").GetArrayLength());
        var next = list.RootElement.GetProperty("nextAfterId").GetInt32();
        using var remaining = JsonDocument.Parse(await reader.GetStringAsync(Path + $"?afterId={next}", ct));
        var pagedIds = list.RootElement.GetProperty("activities").EnumerateArray()
            .Concat(remaining.RootElement.GetProperty("activities").EnumerateArray())
            .Select(row => row.GetProperty("id").GetInt32()).ToHashSet();
        Assert.All(activities.Take(4), activity => Assert.Contains(activity.Id, pagedIds));
        Assert.DoesNotContain(activities[4].Id, pagedIds);
        foreach (var activity in activities.Take(4))
        {
            using var typed = JsonDocument.Parse(await reader.GetStringAsync(Path + $"?type={activity.Type}", ct));
            var filtered = typed.RootElement.GetProperty("activities").EnumerateArray().ToArray();
            Assert.Contains(filtered, row => row.GetProperty("id").GetInt32() == activity.Id);
            Assert.All(filtered, row => Assert.Equal(activity.Type.ToString(), row.GetProperty("type").GetString()));
        }
        var details = await reader.GetStringAsync($"{Path}/{scenario}", ct);
        Assert.Contains("Lang dansk", details);
        Assert.Contains("Long English", details);
        Assert.Contains("short", details);
        Assert.DoesNotContain("SECRET-NOTE", details);
        Assert.DoesNotContain("wordpressId", details);
        Assert.DoesNotContain("maxSignups", details);
        Assert.DoesNotContain("briefing", details);
        Assert.DoesNotContain("roomId", details);
        using var detail = JsonDocument.Parse(details);
        var occurrences = detail.RootElement.GetProperty("activity").GetProperty("occurrences").EnumerateArray().ToArray();
        Assert.Equal(new[] { bothRunId, programmeOnlyRunId }, occurrences.Select(o => o.GetProperty("id").GetInt32()));
        Assert.Single(occurrences[0].GetProperty("additionalBlocks").EnumerateArray());
        using var signup = JsonDocument.Parse(await visitor.GetStringAsync("/api/signup/activities", ct));
        var runIds = signup.RootElement.GetProperty("runs").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).ToArray();
        Assert.Contains(bothRunId, runIds);
        Assert.Contains(signupOnlyRunId, runIds);
        Assert.DoesNotContain(programmeOnlyRunId, runIds);

        // A normal editor may edit the content of an already visible activity without a second approval.
        (await editor.PutAsJsonAsync(Staff(scenario), Fields(activities[0]) with { Title = "Ordinary title edit" }, ct)).EnsureSuccessStatusCode();
        Assert.Contains("Ordinary title edit", await reader.GetStringAsync($"{Path}/{scenario}", ct));

        // Signup-only and programme-only choices are independent, including artwork visibility.
        (await publisher.PutAsJsonAsync(Staff(scenario), Fields(activities[0], true, hidden: true), ct)).EnsureSuccessStatusCode();
        Assert.DoesNotContain("DA-Scenario", await visitor.GetStringAsync("/api/signup/activities", ct));
        Assert.Contains("DA-Scenario", await reader.GetStringAsync($"{Path}/{scenario}", ct));
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
        async Task Upload(bool isPublic)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(png), "file", "test.png");
            form.Add(new StringContent("Test"), "altText");
            form.Add(new StringContent(isPublic.ToString()), "isPublic");
            (await editor.PutAsync($"{Staff(scenario)}/artwork", form, ct)).EnsureSuccessStatusCode();
        }
        await Upload(false);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}/artwork", ct)).StatusCode);
        await Upload(true);
        Assert.Equal(png, await reader.GetByteArrayAsync($"{Path}/{scenario}/artwork", ct));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/api/public/activities/{scenario}/artwork/content", ct)).StatusCode);
        Assert.True((await reader.GetAsync($"{Path}/{scenario}/artwork", ct)).Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"{Path}/{scenario}/artwork", ct)).StatusCode);
        (await publisher.PutAsJsonAsync(Staff(scenario), Fields(activities[0], false), ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}/artwork", ct)).StatusCode);
        Assert.Contains("DA-Scenario", await visitor.GetStringAsync("/api/signup/activities", ct));
        (await publisher.PutAsJsonAsync(Staff(scenario), Fields(activities[0], true), ct)).EnsureSuccessStatusCode();

        using var futureHost = EnabledHost(key, 2028);
        using var futureReader = futureHost.CreateClient();
        futureReader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key));
        Assert.Equal(HttpStatusCode.NotFound, (await futureReader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);

        // System items never appear, including after changing an old approved item back to an ordinary category.
        (await editor.PutAsJsonAsync(Staff(scenario), Fields(activities[0]) with { Type = ActivityType.System }, ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);
        (await editor.PutAsJsonAsync(Staff(scenario), Fields(activities[0]), ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            Assert.Contains(await db.AuditEntries.Where(row => row.TargetType == "programmePublication").ToListAsync(ct),
                entry => entry.TargetId == $"{scenario}/2027" && entry.Action == "delete");
            Assert.Equal(5, await db.Schedules.CountAsync(s => s.ActivityId == scenario, ct));
        }
    }

    [PostgresFact]
    public async Task CheckedCreateRequiresSeparatePrivilegeAndOccurrenceExceptionsAreSavedWithoutCancelling()
    {
        var ct = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        using var host = EnabledHost(key);
        using var reader = host.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key));
        using var visitor = host.CreateClient();
        using var editor = await new TestHelper(host).CreateClientWithPrivilegeAsync("activity_edit");
        using var publisher = await new TestHelper(host).CreateClientWithPrivilegeAsync(["activity_edit", "programme_publish"]);
        var create = new Fastasys.ApiService.Modules.Activities.Catalog.CreateActivityDto
        {
            Title = "New visible quest",
            Type = ActivityType.Quest,
            CanSignUp = true,
            ProgrammeVisible = true,
            ProgrammeYear = 2027
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsJsonAsync("/api/activities", create, ct)).StatusCode);
        var response = await publisher.PostAsJsonAsync("/api/activities", create, ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var activity = await response.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ActivityDto>(ct);
        Assert.NotNull(activity);
        Assert.True(activity.ProgrammeVisible);
        Assert.False(activity.IsHidden);
        var staff = $"/api/activities/{activity.Id}/schedules";
        var start = new DateTimeOffset(2027, 3, 25, 10, 0, 0, TimeSpan.Zero);
        var draft = new Fastasys.ApiService.Modules.Activities.Catalog.CreateScheduleDto(start, start.AddHours(1), null,
            ShowInSignup: true, ShowInProgramme: true);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsJsonAsync(staff, draft, ct)).StatusCode);
        var created = await publisher.PostAsJsonAsync(staff, draft, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var occurrence = await created.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ScheduleDto>(ct);
        Assert.NotNull(occurrence);
        Assert.True(occurrence.ShowInSignup);
        Assert.True(occurrence.ShowInProgramme);
        var oldClient = await editor.PostAsJsonAsync(staff, draft with
        {
            StartTime = start.AddHours(2),
            EndTime = start.AddHours(3),
            ShowInProgramme = null
        }, ct);
        Assert.Equal(HttpStatusCode.Created, oldClient.StatusCode);
        var withoutPermission = await oldClient.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ScheduleDto>(ct);
        Assert.NotNull(withoutPermission);
        Assert.False(withoutPermission.ShowInProgramme);
        var update = new Fastasys.ApiService.Modules.Activities.Catalog.UpdateScheduleDto(start, start.AddHours(1), null,
            ShowInSignup: false, ShowInProgramme: true);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PutAsJsonAsync($"{staff}/{occurrence.Id}", update, ct)).StatusCode);
        var changed = await publisher.PutAsJsonAsync($"{staff}/{occurrence.Id}", update, ct);
        changed.EnsureSuccessStatusCode();
        var hidden = await changed.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ScheduleDto>(ct);
        Assert.NotNull(hidden);
        Assert.False(hidden.ShowInSignup);
        Assert.True(hidden.ShowInProgramme);
        Assert.False(hidden.IsCancelled);
        using var programme = JsonDocument.Parse(await reader.GetStringAsync($"{Path}/{activity.Id}", ct));
        Assert.Equal(occurrence.Id, Assert.Single(programme.RootElement.GetProperty("activity").GetProperty("occurrences")
            .EnumerateArray()).GetProperty("id").GetInt32());
        using var signup = JsonDocument.Parse(await visitor.GetStringAsync("/api/signup/activities", ct));
        var runs = signup.RootElement.GetProperty("runs").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).ToArray();
        Assert.DoesNotContain(occurrence.Id, runs);
        Assert.Contains(withoutPermission.Id, runs);
    }

    [PostgresFact]
    public async Task ExplicitSignupOnlyOccurrenceCannotKeepMeetingPointButUnpublishedDraftAndActualTeamRoomsRemainValid()
    {
        var ct = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        using var host = EnabledHost(key);
        var helper = new TestHelper(host);
        using var editor = await helper.CreateClientWithPrivilegeAsync("activity_edit");
        using var publisher = await helper.CreateClientWithPrivilegeAsync(["activity_edit", "programme_publish"]);
        int activityId, roomId, briefingId, teamRoomId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var activity = new Activity { Title = "Synthetic signup-only", Type = ActivityType.Quest, CanSignUp = true };
            var meeting = new Room { Name = "Meeting" };
            var briefing = new Room { Name = "Briefing" };
            var team = new Room { Name = "Team" };
            db.AddRange(activity, meeting, briefing, team);
            await db.SaveChangesAsync(ct);
            (activityId, roomId, briefingId, teamRoomId) = (activity.Id, meeting.Id, briefing.Id, team.Id);
        }
        var path = $"/api/activities/{activityId}/schedules";
        var start = new DateTimeOffset(2027, 3, 25, 10, 0, 0, TimeSpan.Zero);
        var draft = new Fastasys.ApiService.Modules.Activities.Catalog.CreateScheduleDto(start, start.AddHours(1), roomId);
        var created = await editor.PostAsJsonAsync(path, draft, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ordinary = await created.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ScheduleDto>(ct);
        Assert.NotNull(ordinary);
        Assert.False(ordinary.ShowInProgramme);
        Assert.False(ordinary.SignupOnly);
        Assert.Equal(roomId, ordinary.RoomId);
        var forged = draft with { StartTime = start.AddHours(2), EndTime = start.AddHours(3), SignupOnly = true };
        Assert.Equal(HttpStatusCode.BadRequest, (await editor.PostAsJsonAsync(path, forged, ct)).StatusCode);
        var onlyResponse = await editor.PostAsJsonAsync(path, forged with
        {
            RoomId = null,
            BriefingEnabled = true,
            BriefingStartTime = start.AddHours(1),
            BriefingRoomId = briefingId,
        }, ct);
        Assert.Equal(HttpStatusCode.Created, onlyResponse.StatusCode);
        var only = await onlyResponse.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ScheduleDto>(ct);
        Assert.NotNull(only);
        Assert.True(only.SignupOnly);
        Assert.Null(only.RoomId);
        Assert.Equal(briefingId, only.BriefingRoomId);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            db.Runs.Add(new Run { ScheduleId = only.Id, RoomId = teamRoomId, Number = 1 });
            await db.SaveChangesAsync(ct);
        }
        var update = new Fastasys.ApiService.Modules.Activities.Catalog.UpdateScheduleDto(start.AddHours(2), start.AddHours(3), roomId);
        // The previous client omits SignupOnly; it must not bypass the persisted intent.
        Assert.Equal(HttpStatusCode.BadRequest, (await editor.PutAsJsonAsync($"{path}/{only.Id}", update, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PutAsJsonAsync($"{path}/{only.Id}", update with
        {
            SignupOnly = false,
            ShowInProgramme = true
        }, ct)).StatusCode);
        var publish = await publisher.PutAsJsonAsync($"{path}/{only.Id}", update with { SignupOnly = false, ShowInProgramme = true }, ct);
        publish.EnsureSuccessStatusCode();
        var physical = await publish.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ScheduleDto>(ct);
        Assert.NotNull(physical);
        Assert.False(physical.SignupOnly);
        Assert.Equal(roomId, physical.RoomId);
        var hidden = await publisher.PutAsJsonAsync($"{path}/{only.Id}", update with
        {
            SignupOnly = true,
            ShowInProgramme = false,
            RoomId = null
        }, ct);
        hidden.EnsureSuccessStatusCode();
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var stored = await db.Schedules.AsNoTracking().Include(row => row.Visibility).Include(row => row.Runs)
                .SingleAsync(row => row.Id == only.Id, ct);
            Assert.True(stored.Visibility!.SignupOnly);
            Assert.Null(stored.RoomId);
            Assert.Equal(briefingId, stored.BriefingRoomId);
            Assert.Equal(teamRoomId, Assert.Single(stored.Runs).RoomId);
        }
    }

    [PostgresFact]
    public async Task CurrentAdminWithoutExplicitGrantCanPublishWhileRevokedAdminAndOrdinaryEditorCannot()
    {
        var ct = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        using var host = EnabledHost(key);
        using var reader = host.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key));
        var helper = new TestHelper(host);
        using var admin = await helper.CreateAdminClientAsync();
        using var editor = await helper.CreateClientWithPrivilegeAsync("activity_edit");
        var token = new JwtSecurityTokenHandler().ReadJwtToken(admin.DefaultRequestHeaders.Authorization!.Parameter);
        var userId = int.Parse(token.Claims.Single(c => c.Type is "nameid" or ClaimTypes.NameIdentifier).Value);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var user = await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
                .ThenInclude(r => r.RolePrivileges).ThenInclude(g => g.Privilege).SingleAsync(u => u.Id == userId, ct);
            Assert.Contains(user.UserRoles, r => r.Role.Name == "Admin");
            Assert.DoesNotContain(user.UserRoles.SelectMany(r => r.Role.RolePrivileges), g => g.Privilege.Key == "programme_publish");
        }

        var create = new Fastasys.ApiService.Modules.Activities.Catalog.CreateActivityDto
        {
            Title = "Administrator visibility regression",
            Type = ActivityType.Quest,
            CanSignUp = true,
            ProgrammeVisible = true,
            ProgrammeYear = 2027
        };
        var created = await admin.PostAsJsonAsync("/api/activities", create, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var activity = await created.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ActivityDto>(ct);
        Assert.NotNull(activity);
        Assert.True(activity.ProgrammeVisible);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync($"{Path}/{activity.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync(Path, ct)).StatusCode);
        var activityPath = $"/api/activities/{activity.Id}";
        var schedulePath = $"{activityPath}/schedules";
        var start = new DateTimeOffset(2027, 3, 25, 10, 0, 0, TimeSpan.Zero);
        var schedule = new Fastasys.ApiService.Modules.Activities.Catalog.CreateScheduleDto(start, start.AddHours(1), null,
            ShowInSignup: true, ShowInProgramme: true);
        var occurrenceResponse = await admin.PostAsJsonAsync(schedulePath, schedule, ct);
        Assert.Equal(HttpStatusCode.Created, occurrenceResponse.StatusCode);
        var occurrence = await occurrenceResponse.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ScheduleDto>(ct);
        Assert.NotNull(occurrence);
        Assert.True(occurrence.ShowInProgramme);
        var update = new Fastasys.ApiService.Modules.Activities.Catalog.UpdateActivityDto
        {
            Title = activity.Title,
            Type = ActivityType.Quest,
            CanSignUp = true,
            ProgrammeVisible = false,
            ProgrammeYear = 2027
        };
        (await admin.PutAsJsonAsync(activityPath, update, ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{activity.Id}", ct)).StatusCode);
        (await admin.PutAsJsonAsync(activityPath, update with { ProgrammeVisible = true }, ct)).EnsureSuccessStatusCode();

        // Explicit false on a new resource does not withdraw a published resource, even for an ordinary editor.
        var unpublished = await editor.PostAsJsonAsync("/api/activities", create with
        {
            Title = "Unpublished editor activity",
            ProgrammeVisible = false,
            ProgrammeYear = null
        }, ct);
        Assert.Equal(HttpStatusCode.Created, unpublished.StatusCode);
        var unpublishedActivity = await unpublished.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ActivityDto>(ct);
        Assert.NotNull(unpublishedActivity);
        Assert.False(unpublishedActivity.ProgrammeVisible);
        var unpublishedOccurrence = await editor.PostAsJsonAsync(schedulePath, schedule with
        {
            StartTime = start.AddHours(2),
            EndTime = start.AddHours(3),
            ShowInProgramme = false
        }, ct);
        Assert.Equal(HttpStatusCode.Created, unpublishedOccurrence.StatusCode);
        Assert.False((await unpublishedOccurrence.Content.ReadFromJsonAsync<Fastasys.ApiService.Modules.Activities.Catalog.ScheduleDto>(ct))!.ShowInProgramme);

        // A signed token still claiming Admin must not confer publication after the current DB role is removed.
        // Retain ordinary editing authority to exercise the exact stale-role boundary rather than a blanket 403.
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var user = await db.Users.Include(u => u.UserRoles).SingleAsync(u => u.Id == userId, ct);
            db.UserRoles.RemoveRange(user.UserRoles);
            user.UserRoles.Add(new UserRole
            {
                Role = new Role
                {
                    Name = "replacement-editor-" + userId,
                    RolePrivileges = [new RolePrivilege { Privilege = new Privilege { Name = "activity_edit", Key = "activity_edit" } }]
                }
            });
            await db.SaveChangesAsync(ct);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/activities", create, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync(activityPath, update, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync($"{schedulePath}/{occurrence.Id}",
            new Fastasys.ApiService.Modules.Activities.Catalog.UpdateScheduleDto(start, start.AddHours(1), null, ShowInProgramme: false), ct)).StatusCode);
        (await admin.PutAsJsonAsync(activityPath, update with { ProgrammeVisible = null, ProgrammeYear = null, Title = "Ordinary title edit" }, ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync($"{Path}/{activity.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/activities", create with
        {
            Title = "Revoked Admin ordinary create",
            ProgrammeVisible = false
        }, ct)).StatusCode);
    }

    private WebApplicationFactory<Program> EnabledHost(RSA key, int festivalYear = 2027) => fixture.Factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("ProgrammeAuthentication:Enabled", "true");
        builder.UseSetting("ProgrammeAuthentication:Issuer", Issuer);
        builder.UseSetting("ProgrammeAuthentication:Audience", Audience);
        builder.UseSetting("ProgrammeAuthentication:ClientId", ClientId);
        builder.UseSetting("ProgrammeAuthentication:ServiceAccountSubject", Subject);
        builder.UseSetting("Convention:Start", $"{festivalYear}-03-24");
        builder.ConfigureServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>("ProgrammeKeycloak", options =>
            {
                var config = new OpenIdConnectConfiguration { Issuer = Issuer };
                config.SigningKeys.Add(new RsaSecurityKey(key));
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(config);
            });
        });
    });

    private static string Token(RSA key, string issuer = Issuer, string audience = Audience, string client = ClientId,
        string subject = Subject, string scope = "programme:read", int lifetimeSeconds = 120, string tokenType = "Bearer", bool expired = false)
    {
        var now = DateTime.UtcNow.AddSeconds(expired ? -600 : -1);
        var claims = new[]
        {
            new Claim("azp", client), new Claim("sub", subject), new Claim("typ", tokenType), new Claim("scope", scope),
            new Claim("iat", new DateTimeOffset(now).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64)
        };
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer, audience, claims,
            now, now.AddSeconds(lifetimeSeconds), new SigningCredentials(new RsaSecurityKey(key), SecurityAlgorithms.RsaSha256)));
    }
}
