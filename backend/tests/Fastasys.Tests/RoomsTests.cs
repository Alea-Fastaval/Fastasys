using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class RoomsTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly RoomFieldsDto Fields = new(" B34 ", " Skolen ", 30, " Projektor ");

    [PostgresFact]
    public async Task AnonymousRequestsCannotReadOrWriteEitherRoomEndpoint()
    {
        using var client = factory.CreateClient();
        using var rooms = await client.GetAsync("/api/rooms", Ct);
        using var options = await client.GetAsync("/api/rooms/booking-options", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, rooms.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, options.StatusCode);
        await AssertWritesDenied(client, HttpStatusCode.Unauthorized);
    }

    [PostgresTheory]
    [InlineData("room_view")]
    [InlineData("room_map_edit")]
    public async Task RoomViewAndMapEditDoNotGrantRoomWrites(string privilege)
    {
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync(privilege);
        using var rooms = await client.GetAsync("/api/rooms", Ct);
        Assert.Equal(HttpStatusCode.OK, rooms.StatusCode);
        await AssertWritesDenied(client, HttpStatusCode.Forbidden);
    }

    [PostgresFact]
    public async Task ActivityEditorsStillGetBookingChoicesButNotTheRoomDirectory()
    {
        using (var roomEditor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit"))
            await CreateRoomAsync(roomEditor, Fields with { Name = "Booking option" });

        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_edit");
        using var rooms = await client.GetAsync("/api/rooms", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, rooms.StatusCode);
        await AssertWritesDenied(client, HttpStatusCode.Forbidden);

        using var options = await client.GetAsync("/api/rooms/booking-options", Ct);
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        var choices = await options.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var chosen = Assert.Single(choices.EnumerateArray(), choice => choice.GetProperty("name").GetString() == "Booking option");
        Assert.True(chosen.TryGetProperty("id", out _));
        Assert.False(chosen.TryGetProperty("description", out _));
    }

    [PostgresFact]
    public async Task RoomEditorCreatesUpdatesSeesAndDeletesAnUnusedRoom()
    {
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var room = await CreateRoomAsync(client, Fields);
        Assert.Equal(new RoomDto(room.Id, "B34", "Skolen", 30, "Projektor"), room with { Attributes = [] });
        Assert.Empty(room.Attributes);

        var url = $"/api/rooms/{room.Id}";
        using var updated = await client.PutAsJsonAsync(url, Fields with { Name = "B35", Capacity = 42, Description = null }, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var expected = new RoomDto(room.Id, "B35", "Skolen", 42, "");
        var updatedRoom = await updated.Content.ReadFromJsonAsync<RoomDto>(Ct);
        Assert.NotNull(updatedRoom);
        Assert.Equal(expected, updatedRoom with { Attributes = [] });

        var rooms = await client.GetFromJsonAsync<RoomDto[]>("/api/rooms", Ct);
        Assert.NotNull(rooms);
        Assert.Contains(rooms, item => expected == item with { Attributes = [] });

        using var deleted = await client.DeleteAsync(url, Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var deletedAgain = await client.DeleteAsync(url, Ct);
        Assert.Equal(HttpStatusCode.NotFound, deletedAgain.StatusCode);
        using var updateDeleted = await client.PutAsJsonAsync(url, Fields, Ct);
        Assert.Equal(HttpStatusCode.NotFound, updateDeleted.StatusCode);
    }

    [PostgresFact]
    public async Task RejectsInvalidFieldsWithoutMutatingTheRoom()
    {
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var room = await CreateRoomAsync(client, Fields);

        foreach (var invalid in new[]
        {
            Fields with { Name = "  " },
            Fields with { Location = new string('x', 161) },
            Fields with { Capacity = -1 },
            Fields with { Capacity = 10000 },
            Fields with { Capacity = null },
            Fields with { Description = new string('x', 1201) },
        })
        {
            using var invalidCreate = await client.PostAsJsonAsync("/api/rooms", invalid, Ct);
            using var invalidUpdate = await client.PutAsJsonAsync($"/api/rooms/{room.Id}", invalid, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalidCreate.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, invalidUpdate.StatusCode);
        }

        var rooms = await client.GetFromJsonAsync<RoomDto[]>("/api/rooms", Ct);
        Assert.NotNull(rooms);
        Assert.Contains(rooms, item => room with { Attributes = [] } == item with { Attributes = [] });
    }

    [PostgresTheory]
    [InlineData(0, 9999)]
    [InlineData(9999, 0)]
    public async Task OrdinaryAndSleepingCapacitiesAcceptBothFourDigitBoundaries(int capacity, int sleepingCapacity)
    {
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var room = await CreateRoomAsync(client, Fields with
        {
            Capacity = capacity,
            AllowsSleeping = true,
            SleepingCapacity = sleepingCapacity,
        });
        Assert.Equal(capacity, room.Capacity);
        Assert.True(room.AllowsSleeping);
        Assert.Equal(sleepingCapacity, room.SleepingCapacity);

        var fields = Fields with { Capacity = sleepingCapacity, AllowsSleeping = true, SleepingCapacity = capacity };
        using var response = await client.PutAsJsonAsync($"/api/rooms/{room.Id}", fields, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await response.Content.ReadFromJsonAsync<RoomDto>(Ct);
        Assert.NotNull(saved);
        Assert.Equal(sleepingCapacity, saved.Capacity);
        Assert.Equal(capacity, saved.SleepingCapacity);
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefusesToDeleteRoomUsedByARunOrByASchedule(bool hasRun)
    {
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var room = await CreateRoomAsync(client, Fields);
        int scheduleId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var starts = new DateTime(2027, 3, 25, 16, 0, 0, DateTimeKind.Utc);
            var schedule = new Schedule
            {
                Activity = new Activity { Title = "Booking protection test" },
                StartTime = starts,
                EndTime = starts.AddHours(2),
                RoomId = hasRun ? null : room.Id,
            };
            if (hasRun)
                schedule.Runs.Add(new Run { RoomId = room.Id, Number = 1 });

            db.Schedules.Add(schedule);
            await db.SaveChangesAsync(Ct);
            scheduleId = schedule.Id;
        }

        using var response = await client.DeleteAsync($"/api/rooms/{room.Id}", Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("roomInUse", error.GetProperty("reason").GetString());

        using var verification = factory.Services.CreateScope();
        var database = verification.ServiceProvider.GetRequiredService<FastasysDbContext>();
        Assert.True(await database.Rooms.AnyAsync(candidate => candidate.Id == room.Id, Ct));
        var stored = await database.Schedules.SingleAsync(schedule => schedule.Id == scheduleId, Ct);
        Assert.Equal(hasRun ? (int?)null : room.Id, stored.RoomId);
        if (hasRun)
            Assert.True(await database.Runs.AnyAsync(run => run.ScheduleId == scheduleId && run.RoomId == room.Id, Ct));
    }

    private static async Task AssertWritesDenied(HttpClient client, HttpStatusCode expected)
    {
        using var post = await client.PostAsJsonAsync("/api/rooms", Fields, Ct);
        using var put = await client.PutAsJsonAsync("/api/rooms/1", Fields, Ct);
        using var delete = await client.DeleteAsync("/api/rooms/1", Ct);
        Assert.Equal(expected, post.StatusCode);
        Assert.Equal(expected, put.StatusCode);
        Assert.Equal(expected, delete.StatusCode);
    }

    private static async Task<RoomDto> CreateRoomAsync(HttpClient client, RoomFieldsDto fields)
    {
        using var created = await client.PostAsJsonAsync("/api/rooms", fields, Ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var room = await created.Content.ReadFromJsonAsync<RoomDto>(Ct);
        Assert.NotNull(room);
        return room;
    }
}
