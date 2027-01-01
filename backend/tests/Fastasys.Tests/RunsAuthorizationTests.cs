using Fastasys.ApiService.Modules.Activities.Runs;
using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

// The previous system: viewing a hold needs a role that grants the Groups controller; creating, editing, deleting and
// placing participants also needs the role Activity-admin, Infonaut or admin. Creating, editing and deleting an
// afvikling needs a role that grants those Activity controller methods.
// Fastasys maps that onto the activity_view / activity_edit privileges.
public class RunsAuthorizationTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;
    private TestHelper _testHelper => new(factory);

    private async Task<T> AddAsync<T>(T entity)
        where T : class
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        db.Add(entity);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return entity;
    }

    [PostgresFact]
    public async Task ScopedActivityManager_ProtectsNestedSchedulesRunsAndParticipantRoster()
    {
        var ct = TestContext.Current.CancellationToken;
        using var manager = await _testHelper.CreateClientWithPrivilegeAsync("activity_quest_manage");
        using var viewerWithRoster = await _testHelper.CreateClientWithPrivilegeAsync(["activity_quest_view", "participant_view"]);
        using var global = await _testHelper.CreateClientWithPrivilegeAsync(["activity_edit", "team_assignment_edit"]);
        var start = new DateTimeOffset(2100, 1, 1, 10, 0, 0, TimeSpan.Zero).AddDays(Random.Shared.Next(0, 300_000));
        var own = await AddAsync(new Activity { Title = "Scoped FastaQuest", Type = ActivityType.Quest, MinPlayersPerTeam = 1, MaxPlayersPerTeam = 2 });
        var outside = await AddAsync(new Activity { Title = "Unrelated Junior", Type = ActivityType.Junior, MinPlayersPerTeam = 1, MaxPlayersPerTeam = 2 });
        var room = await AddAsync(new Room { Name = "Scoped room" });
        var participant = await AddAsync(new Participant { FirstName = "Synthetic", LastName = "Player" });
        async Task<ScheduleDto> ScheduleAsync(HttpClient client, int activityId, DateTimeOffset time)
        {
            var response = await client.PostAsJsonAsync($"/api/activities/{activityId}/schedules", new CreateScheduleDto(time, time.AddHours(2), null), ct);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return Assert.IsType<ScheduleDto>(await response.Content.ReadFromJsonAsync<ScheduleDto>(ct));
        }
        var ownSchedule = await ScheduleAsync(manager, own.Id, start);
        var otherSchedule = await ScheduleAsync(global, outside.Id, start.AddDays(1));
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/activities/{outside.Id}/schedules", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/activities/{own.Id}/schedules/{otherSchedule.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync($"/api/activities/{own.Id}/schedules/{otherSchedule.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"/api/activities/{own.Id}/signups", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewerWithRoster.GetAsync($"/api/activities/{own.Id}/signups", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewerWithRoster.GetAsync($"/api/activities/{outside.Id}/signups", ct)).StatusCode);
        async Task<RunDto> RunAsync(int scheduleId)
        {
            var response = await global.PostAsJsonAsync("/api/runs", new CreateRunDto(scheduleId, room.Id), ct);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return Assert.IsType<RunDto>(await response.Content.ReadFromJsonAsync<RunDto>(ct));
        }
        var ownRun = await RunAsync(ownSchedule.Id);
        var otherRun = await RunAsync(otherSchedule.Id);
        Assert.Equal(HttpStatusCode.OK, (await global.PostAsJsonAsync($"/api/runs/{ownRun.Id}/seats", new CreateRunSeatDto(participant.Id, RunSeatRole.Player), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/runs/{otherRun.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsJsonAsync($"/api/runs/{otherRun.Id}", new UpdateRunDto(room.Id), ct)).StatusCode);
        var visible = Assert.IsType<RunDto>(await manager.GetFromJsonAsync<RunDto>($"/api/runs/{ownRun.Id}", ct));
        Assert.Empty(visible.Seats);
        var roster = Assert.IsType<RunDto>(await viewerWithRoster.GetFromJsonAsync<RunDto>($"/api/runs/{ownRun.Id}", ct));
        Assert.Single(roster.Seats);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"/api/runs/{ownRun.Id}/seats", new CreateRunSeatDto(participant.Id, RunSeatRole.Player), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/runs/{ownRun.Id}", new UpdateRunDto(room.Id), ct)).StatusCode);
    }

    [PostgresFact]
    public async Task Anonymous_CannotListRuns()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/runs", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (
                await client.PutAsJsonAsync(
                    "/api/activities/1/schedules/1/cancellation",
                    new UpdateScheduleCancellationDto(true),
                    TestContext.Current.CancellationToken
                )
            ).StatusCode
        );
    }

    [PostgresFact]
    public async Task UserWithoutActivityPrivilege_IsForbidden()
    {
        var client = await _testHelper.CreateClientWithPrivilegeAsync("participant_view");
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/runs", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/runs/1", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/activities/1/schedules", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/activities/1/schedules/1", ct)).StatusCode);
    }

    [PostgresFact]
    public async Task ViewPrivilege_CanRead_ButNotWrite()
    {
        var client = await _testHelper.CreateClientWithPrivilegeAsync("activity_view");
        var ct = TestContext.Current.CancellationToken;

        var list = await client.GetAsync("/api/runs", ct);
        var getSchedule = await client.GetAsync("/api/activities/999999/schedules/999999", ct);
        var createSchedule = await client.PostAsJsonAsync(
            "/api/activities/1/schedules",
            new CreateScheduleDto(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1), null),
            ct
        );
        var updateSchedule = await client.PutAsJsonAsync(
            "/api/activities/1/schedules/1",
            new UpdateScheduleDto(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1), null),
            ct
        );
        var deleteSchedule = await client.DeleteAsync("/api/activities/1/schedules/1", ct);
        var create = await client.PostAsJsonAsync("/api/runs", new CreateRunDto(1, 1), ct);
        var rooms = await client.GetAsync("/api/runs/1/available-rooms", ct);
        var scheduleRooms = await client.GetAsync("/api/runs/schedule/1/available-rooms", ct);
        Assert.Equal(HttpStatusCode.Forbidden, scheduleRooms.StatusCode);
        var update = await client.PutAsJsonAsync("/api/runs/1", new UpdateRunDto(1), ct);
        var delete = await client.DeleteAsync("/api/runs/1?removeParticipants=true", ct);
        var addSeat = await client.PostAsJsonAsync(
            "/api/runs/1/seats",
            new CreateRunSeatDto(1, RunSeatRole.Player),
            ct
        );
        var removeSeat = await client.DeleteAsync("/api/runs/1/seats/1", ct);
        var promoteSeat = await client.PutAsync("/api/runs/1/seats/1/game-master", null, ct);

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        // Allowed to read; the schedule doesn't exist
        Assert.Equal(HttpStatusCode.NotFound, getSchedule.StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (
                await client.PutAsJsonAsync(
                    "/api/activities/1/schedules/1/cancellation",
                    new UpdateScheduleCancellationDto(true),
                    ct
                )
            ).StatusCode
        );
        Assert.Equal(HttpStatusCode.Forbidden, createSchedule.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, updateSchedule.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deleteSchedule.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rooms.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, addSeat.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, removeSeat.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, promoteSeat.StatusCode);
    }

    [PostgresFact]
    public async Task TeamSchedulerCanAllocateTeamsWhileActivityEditorCanManageScheduleAndRooms()
    {
        using var client = await _testHelper.CreateClientWithPrivilegeAsync("activity_edit");
        using var scheduler = await _testHelper.CreateClientWithPrivilegeAsync("team_assignment_edit");
        var ct = TestContext.Current.CancellationToken;

        // The test database is shared, so use a time nobody else books
        var start = new DateTimeOffset(2100, 1, 1, 10, 0, 0, TimeSpan.Zero).AddDays(Random.Shared.Next(0, 300_000));
        var activity = await AddAsync(
            new Activity
            {
                Title = "Holdtest",
                MinPlayersPerTeam = 1,
                MaxPlayersPerTeam = 2,
                GameMastersPerTeam = 1,
            }
        );
        var room = await AddAsync(new Room { Name = "Holdtest lokale A" });
        var participant = await AddAsync(new Participant { FirstName = "Test", LastName = "Spilleder" });

        var scheduleResponse = await client.PostAsJsonAsync(
            $"/api/activities/{activity.Id}/schedules",
            new CreateScheduleDto(start, start.AddHours(4), null),
            ct
        );
        Assert.Equal(HttpStatusCode.Created, scheduleResponse.StatusCode);
        var schedule = await scheduleResponse.Content.ReadFromJsonAsync<ScheduleDto>(ct);
        Assert.NotNull(schedule);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/runs", new CreateRunDto(schedule.Id, room.Id), ct)).StatusCode);
        var available = await scheduler.GetFromJsonAsync<RunRoomDto[]>($"/api/runs/schedule/{schedule.Id}/available-rooms", ct);
        Assert.Contains(available!, option => option.Id == room.Id);
        var runResponse = await scheduler.PostAsJsonAsync("/api/runs", new CreateRunDto(schedule.Id, room.Id), ct);
        Assert.Equal(HttpStatusCode.Created, runResponse.StatusCode);
        var run = await runResponse.Content.ReadFromJsonAsync<RunDto>(ct);
        Assert.NotNull(run);

        // A schedule with a run cannot be deleted
        var scheduleUrl = $"/api/activities/{activity.Id}/schedules/{schedule.Id}";
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync(scheduleUrl, ct)).StatusCode);

        var addSeat = await scheduler.PostAsJsonAsync(
            $"/api/runs/{run.Id}/seats",
            new CreateRunSeatDto(participant.Id, RunSeatRole.Player),
            ct
        );
        Assert.Equal(HttpStatusCode.OK, addSeat.StatusCode);

        var promoteUrl = $"/api/runs/{run.Id}/seats/{participant.Id}/game-master";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsync(promoteUrl, null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scheduler.PutAsync(promoteUrl, null, ct)).StatusCode);

        // The role is serialized by name and a GM without preferences has zero karma
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync($"/api/runs/{run.Id}/seats", new CreateRunSeatDto(participant.Id, RunSeatRole.GameMaster), ct)).StatusCode);
        var get = await scheduler.GetAsync($"/api/runs/{run.Id}", ct);
        var editorRun = Assert.IsType<RunDto>(await client.GetFromJsonAsync<RunDto>($"/api/runs/{run.Id}", ct));
        Assert.Null(Assert.Single(editorRun.Seats).Karma);
        using (var json = JsonDocument.Parse(await get.Content.ReadAsStringAsync(ct)))
        {
            var seat = json.RootElement.GetProperty("seats")[0];
            Assert.Equal("GameMaster", seat.GetProperty("role").GetString());
            Assert.Equal(0, seat.GetProperty("karma").GetInt32());
            Assert.False(json.RootElement.GetProperty("needsGameMasters").GetBoolean());
            Assert.True(json.RootElement.GetProperty("needsPlayers").GetBoolean());
            // Times go out as UTC with a "Z", so the browser converts them to Copenhagen time with the right
            // offset, also across the switch to summer time during Fastaval 2027
            Assert.EndsWith("Z", json.RootElement.GetProperty("startTime").GetString());
            Assert.EndsWith("Z", json.RootElement.GetProperty("endTime").GetString());
        }

        var otherRoom = await AddAsync(new Room { Name = "Holdtest lokale B" });
        var rooms = await client.GetAsync($"/api/runs/{run.Id}/available-rooms", ct);
        var update = await client.PutAsJsonAsync($"/api/runs/{run.Id}", new UpdateRunDto(otherRoom.Id), ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/runs/{run.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/runs/{run.Id}/seats/{participant.Id}", ct)).StatusCode);
        var deleteRefused = await scheduler.DeleteAsync($"/api/runs/{run.Id}", ct);
        var removeSeat = await scheduler.DeleteAsync($"/api/runs/{run.Id}/seats/{participant.Id}", ct);
        var delete = await scheduler.DeleteAsync($"/api/runs/{run.Id}", ct);

        Assert.Equal(HttpStatusCode.OK, rooms.StatusCode);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deleteRefused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, removeSeat.StatusCode);
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);

        // Without runs the schedule can be edited and deleted
        var getSchedule = await client.GetAsync(scheduleUrl, ct);
        var updateSchedule = await client.PutAsJsonAsync(
            scheduleUrl,
            new UpdateScheduleDto(start.AddHours(1), start.AddHours(5), null),
            ct
        );
        var deleteSchedule = await client.DeleteAsync(scheduleUrl, ct);
        var deletedSchedule = await client.GetAsync(scheduleUrl, ct);

        Assert.Equal(HttpStatusCode.OK, getSchedule.StatusCode);
        Assert.Equal(HttpStatusCode.OK, updateSchedule.StatusCode);
        Assert.Equal(HttpStatusCode.OK, deleteSchedule.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletedSchedule.StatusCode);
    }
}
