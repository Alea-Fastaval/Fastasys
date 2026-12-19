using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class RoomUsageTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DayReadRequiresRoomViewAndRejectsDatesOutsideTheConvention()
    {
        const string url = "/api/rooms/usage?day=2027-03-27";
        using var anonymous = factory.CreateClient();
        using var unrelated = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_view");
        using var reader = await new TestHelper(factory).CreateClientWithPrivilegeAsync("room_view");

        using var unauthenticated = await anonymous.GetAsync(url, Ct);
        using var forbidden = await unrelated.GetAsync(url, Ct);
        using var outsideConvention = await reader.GetAsync("/api/rooms/usage?day=2027-03-23", Ct);
        using var allowed = await reader.GetAsync(url, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, outsideConvention.StatusCode);
        allowed.EnsureSuccessStatusCode();
        Assert.True(allowed.Headers.CacheControl?.NoStore);
        var page = Assert.IsType<RoomUsageDto>(await allowed.Content.ReadFromJsonAsync<RoomUsageDto>(Ct));
        Assert.Equal(new DateOnly(2027, 3, 27), page.Day);
    }

    [PostgresFact]
    public async Task DayReadRetainsExactOverlapsAcrossDanishClockChangeAndMasksHiddenBookings()
    {
        await using var testDb = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(testDb.Options);
        await db.Database.MigrateAsync(Ct);
        var saturday = new DateOnly(2027, 3, 27);
        var start = new DateTime(2027, 3, 27, 3, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2027, 3, 28, 2, 0, 0, DateTimeKind.Utc);
        var room = new Room { Name = "Synthetic bookable room" };
        var nonBookable = new Room { Name = "Synthetic non-bookable room", IsBookable = false };
        var carryIn = NewRun(room, "Already running", start.AddMinutes(-20), start.AddMinutes(10));
        var shared = NewRun(room, "Shared use", start.AddMinutes(15), start.AddMinutes(45));
        shared.Schedule.Activity.IsRoomExclusive = false;
        var hidden = NewRun(nonBookable, "Do not disclose", end.AddMinutes(-15), end.AddHours(1));
        hidden.Schedule.Activity.IsHidden = true;
        var cancelled = NewRun(room, "Cancelled", start.AddHours(6), start.AddHours(7));
        cancelled.Schedule.CancelledAt = new DateTimeOffset(start);
        var meetingOnly = NewRun(room, "Meeting point only", start.AddHours(8), start.AddHours(9)).Schedule;
        meetingOnly.Room = room;
        db.AddRange(
            carryIn,
            shared,
            hidden,
            cancelled,
            meetingOnly,
            NewRun(room, "Touches start", start.AddHours(-1), start),
            NewRun(room, "Touches end", end, end.AddHours(1)),
            NewRun(room, "Invalid times", start.AddHours(2), start.AddHours(2))
        );
        await db.SaveChangesAsync(Ct);

        var controller = new RoomUsageController(
            db,
            Options.Create(new ConventionOptions { Start = saturday.AddDays(-3), End = saturday.AddDays(2) }),
            TimeProvider.System
        );
        var result = await controller.Get(saturday, Ct);
        var page = Assert.IsType<RoomUsageDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(start, page.Start);
        Assert.Equal(end, page.End);
        Assert.Equal(TimeSpan.FromHours(23), page.End - page.Start);
        Assert.Collection(
            page.Bookings,
            row =>
            {
                Assert.Equal(room.Id, row.RoomId);
                Assert.Equal(carryIn.Schedule.ActivityId, row.ActivityId);
                Assert.Equal(carryIn.Schedule.StartTime, row.Start);
                Assert.Equal(carryIn.Schedule.EndTime, row.End);
                Assert.True(row.IsExclusive);
            },
            row =>
            {
                Assert.Equal("Shared use", row.ActivityName);
                Assert.False(row.IsExclusive);
                Assert.Equal(1, row.TeamNumber);
            },
            row =>
            {
                Assert.Equal(nonBookable.Id, row.RoomId);
                Assert.Equal(hidden.Schedule.EndTime, row.End);
                Assert.Null(row.ActivityId);
                Assert.Null(row.ActivityName);
                Assert.Null(row.TeamNumber);
            }
        );
    }

    private static Run NewRun(Room room, string title, DateTime start, DateTime end) =>
        new()
        {
            Number = 1,
            Room = room,
            Schedule = new Schedule
            {
                StartTime = start,
                EndTime = end,
                Activity = new Activity { Title = title },
            },
        };
}
