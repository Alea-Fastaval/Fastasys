using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Modules.Activities.Runs;
using Fastasys.ApiService.Modules.Activities.Karma;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fastasys.Tests;

public sealed class RoomBookingTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly RoomFieldsDto Fields = new("Booking test", "Fastaval", 12, null);

    [PostgresFact]
    public async Task BookabilityIsOptionalAndFalseSurvivesLegacyUpdates()
    {
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var defaults = await CreateRoomAsync(editor, Fields);
        Assert.True(defaults.IsBookable);

        var disabled = await CreateRoomAsync(editor, Fields with { IsBookable = false });
        Assert.False(disabled.IsBookable);
        var url = $"/api/rooms/{disabled.Id}";
        using var legacyUpdate = await editor.PutAsJsonAsync(url, Fields with { Name = "Renamed" }, Ct);
        legacyUpdate.EnsureSuccessStatusCode();
        Assert.False(Assert.IsType<RoomDto>(await legacyUpdate.Content.ReadFromJsonAsync<RoomDto>(Ct)).IsBookable);
        Assert.False(Assert.IsType<RoomDto>(await editor.GetFromJsonAsync<RoomDto>(url, Ct)).IsBookable);

        using var activityEditor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_edit");
        var meetingPoints = await activityEditor.GetFromJsonAsync<BookingRoomOptionDto[]>("/api/rooms/booking-options", Ct);
        Assert.DoesNotContain(meetingPoints!, option => option.Id == disabled.Id);
        Assert.Contains(meetingPoints!, option => option.Id == defaults.Id && option.Location == "Fastaval");

        using var explicitlyEnable = await editor.PutAsJsonAsync(url, Fields with { IsBookable = true }, Ct);
        explicitlyEnable.EnsureSuccessStatusCode();
        Assert.True(Assert.IsType<RoomDto>(await editor.GetFromJsonAsync<RoomDto>(url, Ct)).IsBookable);
        var updatedChoices = await activityEditor.GetFromJsonAsync<BookingRoomOptionDto[]>("/api/rooms/booking-options", Ct);
        Assert.Contains(updatedChoices!, option => option.Id == disabled.Id);
    }

    [PostgresFact]
    public async Task RoomActivitiesShowOnlyVisibleCurrentConventionRunsAndNoSeats()
    {
        using var reader = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_view");
        using var unrelated = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_edit");
        using var anonymous = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();

        var room = new Room { Name = "Activity room", IsBookable = false };
        var otherRoom = new Room { Name = "Other room" };
        // 1 January 2027, 00:00 in Copenhagen, still 31 December in UTC.
        var boundary = new DateTime(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc);
        var atMidnight = NewSchedule("Earlier", boundary);
        var later = NewSchedule("Later", boundary.AddHours(3));
        var runs = new[]
        {
            NewRun(later, room, 1),
            NewRun(NewSchedule("Last year", boundary.AddMinutes(-1)), room, 1),
            NewRun(NewSchedule("Next year", boundary.AddYears(1)), room, 1),
            NewRun(atMidnight, room, 3),
            NewRun(atMidnight, room, 1),
            NewRun(NewSchedule("Cancelled", boundary.AddHours(8), cancelled: true), room, 1),
            NewRun(NewSchedule("Hidden", boundary.AddHours(12), hidden: true), room, 1),
            NewRun(NewSchedule("Elsewhere", boundary.AddHours(14)), otherRoom, 1),
        };
        var meetingOnly = NewSchedule("Only meeting point", boundary.AddHours(15));
        meetingOnly.Room = room;
        db.Add(meetingOnly);
        db.Runs.AddRange(runs);
        await db.SaveChangesAsync(Ct);

        var url = $"/api/rooms/{room.Id}/activities";
        using var unauthenticated = await anonymous.GetAsync(url, Ct);
        using var forbidden = await unrelated.GetAsync(url, Ct);
        using var missing = await reader.GetAsync("/api/rooms/2147483647/activities", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var json = await reader.GetFromJsonAsync<JsonElement>(url, Ct);
        var rows = json.EnumerateArray().ToArray();
        Assert.Equal([runs[4].Id, runs[3].Id, runs[0].Id], rows.Select(row => row.GetProperty("id").GetInt32()));
        Assert.Equal(atMidnight.ActivityId, rows[0].GetProperty("activityId").GetInt32());
        Assert.Equal("Earlier", rows[0].GetProperty("activityName").GetString());
        Assert.Equal(boundary, rows[0].GetProperty("start").GetDateTime());
        Assert.Equal(boundary.AddHours(1), rows[0].GetProperty("end").GetDateTime());
        Assert.Equal(1, rows[0].GetProperty("teamNumber").GetInt32());
        Assert.Equal(new[] { "activityId", "activityName", "end", "id", "start", "teamNumber" },
            rows[0].EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [PostgresFact]
    public async Task NonBookableRoomsCannotBeNewAllocationsButExistingRunsCanStay()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var retained = new Room { Name = "Keep this room", IsBookable = false };
        var unavailable = new Room { Name = "No new bookings", IsBookable = false };
        var available = new Room { Name = "Available" };
        var start = new DateTime(2027, 3, 25, 16, 0, 0, DateTimeKind.Utc);
        var existing = NewRun(NewSchedule("Existing", start), retained, 1);
        var newSchedule = NewSchedule("New", start);
        db.AddRange(existing, unavailable, available, newSchedule);
        await db.SaveChangesAsync(Ct);

        var runs = new RunsController(db, NullLogger<RunsController>.Instance, new KarmaService(db), TestRoomFacts.Booking(db), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(db), new ActivityRunTestServices(db));
        var choices = Assert.IsType<OkObjectResult>((await runs.GetAvailableRooms(existing.Id)).Result);
        Assert.Equal(available.Id, Assert.Single(Assert.IsAssignableFrom<IEnumerable<RunRoomDto>>(choices.Value)).Id);
        Assert.IsType<BadRequestObjectResult>((await runs.Update(existing.Id, new UpdateRunDto(unavailable.Id))).Result);
        Assert.IsType<OkObjectResult>((await runs.Update(existing.Id, new UpdateRunDto(retained.Id))).Result);
        Assert.Equal(retained.Id, existing.RoomId);

        var newChoices = Assert.IsType<OkObjectResult>((await runs.GetAvailableRoomsForSchedule(newSchedule.Id)).Result);
        Assert.Equal(available.Id, Assert.Single(Assert.IsAssignableFrom<IEnumerable<RunRoomDto>>(newChoices.Value)).Id);
        Assert.IsType<ConflictObjectResult>((await runs.Create(new CreateRunDto(newSchedule.Id, unavailable.Id))).Result);

        var created = Assert.IsType<CreatedAtActionResult>((await runs.Create(new CreateRunDto(newSchedule.Id, available.Id))).Result);
        Assert.Equal(available.Id, Assert.IsType<RunDto>(created.Value).RoomId);
        Assert.IsType<ConflictObjectResult>((await runs.Create(new CreateRunDto(newSchedule.Id, available.Id))).Result);
    }

    [PostgresFact]
    public async Task PhotoCountIncludesImagesOnlyAndAgreesBetweenListAndDetail()
    {
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_edit");
        var room = await CreateRoomAsync(editor, Fields);
        var other = await CreateRoomAsync(editor, Fields);
        Assert.Equal(0, room.PhotoCount);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            db.RoomAttachments.AddRange(
                NewAttachment(room.Id, "image/png"),
                NewAttachment(room.Id, "image/jpeg"),
                NewAttachment(room.Id, "application/pdf"),
                NewAttachment(other.Id, "image/png"));
            await db.SaveChangesAsync(Ct);
        }

        var rooms = await editor.GetFromJsonAsync<RoomDto[]>("/api/rooms", Ct);
        var url = $"/api/rooms/{room.Id}";
        var detail = await editor.GetFromJsonAsync<RoomDto>(url, Ct);
        using var response = await editor.PutAsJsonAsync(url, Fields, Ct);
        response.EnsureSuccessStatusCode();
        var updated = await response.Content.ReadFromJsonAsync<RoomDto>(Ct);

        Assert.Equal(2, Assert.Single(rooms!, candidate => candidate.Id == room.Id).PhotoCount);
        Assert.Equal(1, Assert.Single(rooms!, candidate => candidate.Id == other.Id).PhotoCount);
        Assert.Equal(2, Assert.IsType<RoomDto>(detail).PhotoCount);
        Assert.Equal(2, Assert.IsType<RoomDto>(updated).PhotoCount);
    }

    [PostgresFact]
    public async Task MigrationPreservesExistingRoomsAndAllowsFalseAndCascadesAttachments()
    {
        await using var testDb = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(testDb.Options);
        await db.GetService<IMigrator>().MigrateAsync("20261215194953_AddRoomAttributes", Ct);
        var oldRoomId = await db.Database.SqlQuery<int>($"""
            INSERT INTO "Rooms" ("Name", "Location", "Capacity", "Description", "AllowsSleeping")
            VALUES ('Original room', 'Fastaval', 25, 'Legacy description', FALSE) RETURNING "Id"
            """).ToListAsync(Ct);
        await db.Database.MigrateAsync(Ct);

        var original = await db.Rooms.SingleAsync(room => room.Id == oldRoomId[0], Ct);
        Assert.Equal("Legacy description", original.Description);
        Assert.True(original.IsBookable);
        var disabled = new Room { Name = "New room", IsBookable = false };
        db.Rooms.Add(disabled);
        await db.SaveChangesAsync(Ct);
        var attachment = NewAttachment(disabled.Id, "image/png");
        db.RoomAttachments.Add(attachment);
        await db.SaveChangesAsync(Ct);

        await using var fresh = new FastasysDbContext(testDb.Options);
        var saved = await fresh.Rooms.SingleAsync(room => room.Id == disabled.Id, Ct);
        Assert.False(saved.IsBookable);
        Assert.True(await fresh.RoomAttachments.AnyAsync(item => item.Id == attachment.Id, Ct));
        fresh.Rooms.Remove(saved);
        await fresh.SaveChangesAsync(Ct);
        Assert.False(await fresh.RoomAttachments.AnyAsync(item => item.Id == attachment.Id, Ct));
    }

    private static Schedule NewSchedule(string title, DateTime start, bool cancelled = false, bool hidden = false) => new()
    {
        StartTime = start,
        EndTime = start.AddHours(1),
        CancelledAt = cancelled ? new DateTimeOffset(start) : null,
        Activity = new Activity { Title = title, IsHidden = hidden },
    };

    private static Run NewRun(Schedule schedule, Room room, int number) => new()
    {
        Schedule = schedule,
        Room = room,
        Number = number,
    };

    private static RoomAttachment NewAttachment(int roomId, string contentType) => new()
    {
        Id = Guid.NewGuid(),
        RoomId = roomId,
        FileName = "example",
        ContentType = contentType,
        Size = 1,
        Bytes = [0],
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private static async Task<RoomDto> CreateRoomAsync(HttpClient client, RoomFieldsDto fields)
    {
        using var response = await client.PostAsJsonAsync("/api/rooms", fields, Ct);
        response.EnsureSuccessStatusCode();
        return Assert.IsType<RoomDto>(await response.Content.ReadFromJsonAsync<RoomDto>(Ct));
    }
}
