using Microsoft.EntityFrameworkCore;
using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

// The previous system: every activity admin page requires a logged-in user whose role grants the Activity controller method.
// Fastasys maps that onto the activity_view / activity_edit privileges.
public class ActivitiesAuthorizationTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;
    private TestHelper _testHelper => new(factory);

    private static T NewActivity<T>(string title)
        where T : ActivityFieldsDto, new() =>
        new T
        {
            Title = title,
            Type = ActivityType.Scenario,
            DurationHours = 4,
            MinPlayersPerTeam = 3,
            MaxPlayersPerTeam = 5,
            GameMastersPerTeam = 1,
            Price = 30,
            CanSignUp = true,
            IsRoomExclusive = true,
            IsTimeExclusive = true,
            PlayerLanguage = ActivityLanguage.Danish,
            GameMasterLanguage = ActivityLanguage.Danish,
            KarmaType = KarmaType.None,
            AutoSignupCategory = AutoSignupCategory.None,
        };

    [PostgresTheory]
    [InlineData(ActivityType.Scenario, "scenario")]
    [InlineData(ActivityType.Quest, "quest")]
    [InlineData(ActivityType.BoardGame, "boardgame")]
    [InlineData(ActivityType.Junior, "junior")]
    public async Task ScopedPrivileges_RestrictCatalogReadsAndWrites(ActivityType kind, string scopeKey)
    {
        var ct = TestContext.Current.CancellationToken;
        using var manager = await _testHelper.CreateClientWithPrivilegeAsync($"activity_{scopeKey}_manage");
        using var viewer = await _testHelper.CreateClientWithPrivilegeAsync($"activity_{scopeKey}_view");
        using var global = await _testHelper.CreateClientWithPrivilegeAsync("activity_edit");
        var other = kind == ActivityType.Quest ? ActivityType.Scenario : ActivityType.Quest;
        var ownCreate = await manager.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Scoped own") with { Type = kind }, ct);
        Assert.Equal(HttpStatusCode.Created, ownCreate.StatusCode);
        var own = Assert.IsType<ActivityDto>(await ownCreate.Content.ReadFromJsonAsync<ActivityDto>(ct));
        var externalCreate = await global.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Scoped external") with { Type = other }, ct);
        Assert.Equal(HttpStatusCode.Created, externalCreate.StatusCode);
        var external = Assert.IsType<ActivityDto>(await externalCreate.Content.ReadFromJsonAsync<ActivityDto>(ct));
        foreach (var client in new[] { manager, viewer })
        {
            var list = await client.GetFromJsonAsync<ActivitySummaryDto[]>("/api/activities", ct);
            Assert.NotNull(list);
            Assert.Contains(list, a => a.Id == own.Id);
            Assert.All(list, a => Assert.Equal(kind, a.Type));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/activities/{own.Id}", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/activities/{external.Id}", ct)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Forbidden") with { Type = kind }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Forbidden") with { Type = other }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Forbidden") with { Type = ActivityType.System }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsJsonAsync($"/api/activities/{external.Id}", NewActivity<UpdateActivityDto>("Forbidden") with { Type = kind }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync($"/api/activities/{external.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync($"/api/activities/{own.Id}", NewActivity<UpdateActivityDto>("Forbidden") with { Type = other }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"/api/activities/{own.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/activities/{own.Id}", NewActivity<UpdateActivityDto>("Changed") with { Type = kind }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.DeleteAsync($"/api/activities/{own.Id}", ct)).StatusCode);
    }

    [PostgresTheory]
    [InlineData("activity_view")]
    [InlineData("activity_edit")]
    [InlineData("team_assignment_edit")]
    public async Task ReplacingGlobalActivityRightsWithScope_RevokesGlobalPoliciesOnExistingToken(string oldGlobal)
    {
        var ct = TestContext.Current.CancellationToken;
        using var editor = await _testHelper.CreateClientWithPrivilegeAsync("activity_edit");
        using var user = await _testHelper.CreateClientWithPrivilegeAsync([oldGlobal, "activity_quest_manage", "participant_view", "room_view"]);
        var unrelatedResponse = await editor.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Unrelated scenario"), ct);
        var unrelated = Assert.IsType<ActivityDto>(await unrelatedResponse.Content.ReadFromJsonAsync<ActivityDto>(ct));
        var ownResponse = await user.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Own FastaQuest") with { Type = ActivityType.Quest }, ct);
        var own = Assert.IsType<ActivityDto>(await ownResponse.Content.ReadFromJsonAsync<ActivityDto>(ct));
        using var me = JsonDocument.Parse(await user.GetStringAsync("/api/auth/me", ct));
        var userId = int.Parse(me.RootElement.GetProperty("userId").GetString()!);
        var before = Assert.IsType<ParticipantOptionsDto>(await user.GetFromJsonAsync<ParticipantOptionsDto>("/api/participants/options", ct));
        Assert.Contains(before.Activities, activity => activity.Id == unrelated.Id);
        var search = new { steps = new[] { new { criteria = new { activityId = unrelated.Id } } }, columns = Array.Empty<string>() };
        Assert.Equal(HttpStatusCode.OK, (await user.PostAsJsonAsync("/api/participants/search", search, ct)).StatusCode);
        // Missing booking still yields 404 for a global viewer, rather than policy denial.
        var roomBooking = "/api/rooms/usage/bookings/2147483647";
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync(roomBooking, ct)).StatusCode);
        if (oldGlobal == "team_assignment_edit")
            Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/activities/karma-defaults", ct)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fastasys.ApiService.Data.FastasysDbContext>();
            var staff = await db.Users.Include(u => u.UserRoles).ThenInclude(ur => ur.Role).ThenInclude(r => r.RolePrivileges).ThenInclude(rp => rp.Privilege)
                .SingleAsync(u => u.Id == userId, ct);
            db.RemoveRange(staff.UserRoles.SelectMany(ur => ur.Role.RolePrivileges).Where(rp => rp.Privilege.Key == oldGlobal));
            await db.SaveChangesAsync(ct);
        }
        var list = await user.GetFromJsonAsync<ActivitySummaryDto[]>("/api/activities", ct);
        Assert.Contains(list!, activity => activity.Id == own.Id);
        Assert.All(list!, activity => Assert.Equal(ActivityType.Quest, activity.Type));
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync($"/api/activities/{unrelated.Id}", ct)).StatusCode);
        var after = Assert.IsType<ParticipantOptionsDto>(await user.GetFromJsonAsync<ParticipantOptionsDto>("/api/participants/options", ct));
        Assert.Empty(after.Activities);
        Assert.Empty(after.Games);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/participants/search", search, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(roomBooking, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/activities/karma-defaults", ct)).StatusCode);
    }

    [PostgresFact]
    public async Task RevokingScope_TakesEffectWithTheExistingToken()
    {
        var ct = TestContext.Current.CancellationToken;
        using var manager = await _testHelper.CreateClientWithPrivilegeAsync("activity_quest_manage");
        using var current = JsonDocument.Parse(await manager.GetStringAsync("/api/auth/me", ct));
        var userId = int.Parse(current.RootElement.GetProperty("userId").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/activities", ct)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fastasys.ApiService.Data.FastasysDbContext>();
            var user = await db.Users.Include(u => u.UserRoles).SingleAsync(u => u.Id == userId, ct);
            db.RemoveRange(user.UserRoles);
            await db.SaveChangesAsync(ct);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/activities", ct)).StatusCode);
        using var updated = JsonDocument.Parse(await manager.GetStringAsync("/api/auth/me", ct));
        Assert.DoesNotContain(updated.RootElement.GetProperty("privileges").EnumerateArray(), p => p.GetString() == "activity_quest_manage");
    }

    [PostgresFact]
    public async Task ScopedPermissions_UnionScopesWithoutExpandingManagement()
    {
        var ct = TestContext.Current.CancellationToken;
        using var global = await _testHelper.CreateClientWithPrivilegeAsync("activity_edit");
        using var mixed = await _testHelper.CreateClientWithPrivilegeAsync(["activity_quest_manage", "activity_junior_view"]);
        var juniorResponse = await global.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Junior") with { Type = ActivityType.Junior }, ct);
        Assert.Equal(HttpStatusCode.Created, juniorResponse.StatusCode);
        var junior = Assert.IsType<ActivityDto>(await juniorResponse.Content.ReadFromJsonAsync<ActivityDto>(ct));
        var list = await mixed.GetFromJsonAsync<ActivitySummaryDto[]>("/api/activities", ct);
        Assert.Contains(list!, a => a.Id == junior.Id);
        Assert.All(list!, a => Assert.Contains(a.Type, new[] { ActivityType.Quest, ActivityType.Junior }));
        Assert.Equal(HttpStatusCode.NotFound, (await mixed.DeleteAsync($"/api/activities/{junior.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mixed.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Forbidden Junior") with { Type = ActivityType.Junior }, ct)).StatusCode);
    }

    [PostgresFact]
    public async Task Anonymous_CannotListActivities()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/activities", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [PostgresFact]
    public async Task UserWithoutActivityPrivilege_IsForbidden()
    {
        var client = await _testHelper.CreateClientWithPrivilegeAsync("participant_view");

        var response = await client.GetAsync("/api/activities", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [PostgresFact]
    public async Task ViewPrivilege_CanRead_ButNotWrite()
    {
        var client = await _testHelper.CreateClientWithPrivilegeAsync("activity_view");
        var ct = TestContext.Current.CancellationToken;

        var list = await client.GetAsync("/api/activities", ct);
        var create = await client.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Kun læse"), ct);
        var update = await client.PutAsJsonAsync("/api/activities/1", NewActivity<UpdateActivityDto>("Kun læse"), ct);
        var delete = await client.DeleteAsync("/api/activities/1", ct);

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
    }

    [PostgresFact]
    public async Task EditPrivilege_CanCreateReadUpdateAndDelete()
    {
        var client = await _testHelper.CreateClientWithPrivilegeAsync("activity_edit");
        var ct = TestContext.Current.CancellationToken;

        var create = await client.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Redigerbar"), ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<ActivityDto>(ct);
        Assert.NotNull(created);

        var get = await client.GetAsync($"/api/activities/{created.Id}", ct);
        var update = await client.PutAsJsonAsync(
            $"/api/activities/{created.Id}",
            NewActivity<UpdateActivityDto>("Redigeret"),
            ct
        );
        var delete = await client.DeleteAsync($"/api/activities/{created.Id}", ct);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
    }

    [PostgresFact]
    public async Task Activity_EnumsAreSerializedAsNames()
    {
        var client = await _testHelper.CreateClientWithPrivilegeAsync(["activity_edit", "team_assignment_edit"]);
        var ct = TestContext.Current.CancellationToken;

        var getActivities = await client.GetAsync("/api/activities", ct);
        Assert.Equal(HttpStatusCode.OK, getActivities.StatusCode);

        var create = await client.PostAsJsonAsync(
            "/api/activities",
            NewActivity<CreateActivityDto>("Enum-navne") with
            {
                KarmaType = KarmaType.Big,
            },
            ct
        );
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var json = JsonDocument.Parse(await create.Content.ReadAsStringAsync(ct));

        Assert.Equal("Scenario", json.RootElement.GetProperty("type").GetString());
        Assert.Equal("Big", json.RootElement.GetProperty("karmaType").GetString());
        Assert.Equal("Danish", json.RootElement.GetProperty("playerLanguage").GetString());
        Assert.Equal("None", json.RootElement.GetProperty("autoSignupCategory").GetString());
    }

    [PostgresFact]
    public async Task ActivityEditorCannotReadOrOverwriteKarmaWithoutTeamPlacement()
    {
        var ct = TestContext.Current.CancellationToken;
        using var editor = await _testHelper.CreateClientWithPrivilegeAsync("activity_edit");
        using var scheduler = await _testHelper.CreateClientWithPrivilegeAsync("team_assignment_edit");
        using var both = await _testHelper.CreateClientWithPrivilegeAsync(["activity_edit", "team_assignment_edit"]);
        var created = await both.PostAsJsonAsync("/api/activities",
            NewActivity<CreateActivityDto>("Karmatjek") with { KarmaType = KarmaType.Small }, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var activity = Assert.IsType<ActivityDto>(await created.Content.ReadFromJsonAsync<ActivityDto>(ct));
        var url = $"/api/activities/{activity.Id}";
        Assert.Null((await editor.GetFromJsonAsync<ActivityDto>(url, ct))!.KarmaType);

        // A legacy or crafted client cannot change karma when saving an ordinary activity edit.
        var edit = NewActivity<UpdateActivityDto>("Ny titel") with { KarmaType = KarmaType.Big };
        using var changed = await editor.PutAsJsonAsync(url, edit, ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Null((await changed.Content.ReadFromJsonAsync<ActivityDto>(ct))!.KarmaType);
        var viewed = Assert.IsType<ActivityDto>(await scheduler.GetFromJsonAsync<ActivityDto>(url, ct));
        Assert.Equal("Ny titel", viewed.Title);
        Assert.Equal(KarmaType.Small, viewed.KarmaType);
        Assert.Equal(HttpStatusCode.Forbidden, (await scheduler.PutAsJsonAsync(url, edit, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await both.PutAsJsonAsync(url, edit, ct)).StatusCode);
        Assert.Equal(KarmaType.Big, (await scheduler.GetFromJsonAsync<ActivityDto>(url, ct))!.KarmaType);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await editor.PatchAsJsonAsync(url + "/karma", new UpdateActivityKarmaDto(KarmaType.None), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await scheduler.PatchAsJsonAsync(url + "/karma", new UpdateActivityKarmaDto(null), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await scheduler.PatchAsJsonAsync(url + "/karma", new UpdateActivityKarmaDto(KarmaType.None), ct)).StatusCode);
        Assert.Equal(KarmaType.None, (await scheduler.GetFromJsonAsync<ActivityDto>(url, ct))!.KarmaType);
        Assert.Equal("Ny titel", (await scheduler.GetFromJsonAsync<ActivityDto>(url, ct))!.Title);
    }

    [PostgresFact]
    public async Task Activity_EditorMayCreateAndViewerMayReadInclusiveAgeRange()
    {
        // The legacy maximum age is restored; age bounds are visible through authorized activity read/write APIs.
        var client = await _testHelper.CreateClientWithPrivilegeAsync(["activity_edit", "activity_view"]);
        var ct = TestContext.Current.CancellationToken;
        var body = JsonSerializer
            .SerializeToNode(
                NewActivity<CreateActivityDto>("Med aldersgrænser") with
                {
                    MinAge = 12,
                },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            )!
            .AsObject();
        body["maxAge"] = 17;

        var create = await client.PostAsJsonAsync("/api/activities", body, ct);
        using var json = JsonDocument.Parse(await create.Content.ReadAsStringAsync(ct));

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Equal(12, json.RootElement.GetProperty("minAge").GetInt32());
        Assert.Equal(17, json.RootElement.GetProperty("maxAge").GetInt32());

        var viewer = await _testHelper.CreateClientWithPrivilegeAsync("activity_view");
        var activityId = json.RootElement.GetProperty("id").GetInt32();
        var result = await viewer.GetFromJsonAsync<ActivityDto>($"/api/activities/{activityId}", ct);
        Assert.NotNull(result);
        Assert.Equal(12, result.MinAge);
        Assert.Equal(17, result.MaxAge);
    }

    // The previous system shows the activity page's signup tables to everyone who may see the activity page
    [PostgresFact]
    public async Task SignupTables_AreOpenToTheActivityViewRight()
    {
        var ct = TestContext.Current.CancellationToken;
        var viewer = await _testHelper.CreateClientWithPrivilegeAsync("activity_view");
        var other = await _testHelper.CreateClientWithPrivilegeAsync("participant_view");
        var editor = await _testHelper.CreateClientWithPrivilegeAsync("activity_edit");
        var created = await (await editor.PostAsJsonAsync("/api/activities", NewActivity<CreateActivityDto>("Tilmeldinger"), ct)).Content.ReadFromJsonAsync<ActivityDto>(ct);
        Assert.NotNull(created);

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/activities/{created.Id}/signups", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync($"/api/activities/{created.Id}/signups", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync($"/api/activities/{created.Id}/signups", ct)).StatusCode);
    }
}
