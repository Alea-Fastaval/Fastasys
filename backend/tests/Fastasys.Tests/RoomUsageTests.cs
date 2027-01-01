using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.ReadProjections.Rooms;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
        using var roomOnlyDetail = await reader.GetAsync("/api/rooms/usage/bookings/1", Ct);
        using var activityOnlyDetail = await unrelated.GetAsync("/api/rooms/usage/bookings/1", Ct);
        using var planner = await new TestHelper(factory).CreateClientWithPrivilegeAsync([
            "room_view",
            "activity_view",
        ]);
        using var missingDetail = await planner.GetAsync("/api/rooms/usage/bookings/0", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, outsideConvention.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, roomOnlyDetail.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, activityOnlyDetail.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingDetail.StatusCode);
        allowed.EnsureSuccessStatusCode();
        Assert.True(allowed.Headers.CacheControl?.NoStore);
        var page = Assert.IsType<RoomUsageDto>(await allowed.Content.ReadFromJsonAsync<RoomUsageDto>(Ct));
        Assert.Equal(new DateOnly(2027, 3, 27), page.Day);
    }

    [PostgresFact]
    public async Task UsageShowsBothBlocksSeparatelyAndMasksContinuationWhenActivityViewIsMissing()
    {
        await using var testDb = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(testDb.Options);
        var day = new DateOnly(2027, 3, 26);
        var start = new DateTime(2027, 3, 26, 8, 0, 0, DateTimeKind.Utc);
        var firstRoom = new Room { Name = "First room" };
        var sharedRoom = new Room { Name = "Shared room" };
        var run = NewRun(firstRoom, "Synthetic split activity", start, start.AddHours(2));
        run.Schedule.AdditionalBlocks.Add(new ScheduleBlock
        {
            StartTime = start.AddHours(5),
            EndTime = start.AddHours(7),
            Room = sharedRoom,
        });
        db.Runs.Add(run);
        await db.SaveChangesAsync(Ct);

        var controller = new RoomUsageController(db,
            Options.Create(new ConventionOptions { Start = day.AddDays(-1), End = day.AddDays(1) }), TimeProvider.System,
            factory.Services.GetRequiredService<IAuthorizationService>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("privilege", "room_view")], "test")),
                },
            },
        };
        var result = await controller.Get(day, Ct);
        var usages = Assert.IsType<RoomUsageDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(2, usages.Bookings.Count);
        Assert.Contains(usages.Bookings, entry => entry.RoomId == firstRoom.Id && entry.End == start.AddHours(2));
        Assert.Contains(usages.Bookings, entry => entry.RoomId == sharedRoom.Id && entry.Start == start.AddHours(5));
        Assert.All(usages.Bookings, entry => { Assert.Null(entry.ActivityId); Assert.Null(entry.ActivityName); });
    }

    [PostgresFact]
    public async Task DayReadRetainsExactOverlapsAcrossDanishClockChangeAndMasksHiddenBookings()
    {
        await using var testDb = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(testDb.Options);
        var saturday = new DateOnly(2027, 3, 27);
        var start = new DateTime(2027, 3, 27, 3, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2027, 3, 28, 2, 0, 0, DateTimeKind.Utc);
        var room = new Room { Name = "Synthetic bookable room" };
        var nonBookable = new Room { Name = "Synthetic non-bookable room", IsBookable = false };
        var carryIn = NewRun(room, "Already running", start.AddMinutes(-20), start.AddMinutes(10));
        var shared = NewRun(room, "Shared use", start.AddMinutes(15), start.AddMinutes(45));
        shared.Schedule.Activity.IsRoomExclusive = false;
        var hidden = NewRun(room, "Do not disclose", end.AddMinutes(-15), end.AddHours(1));
        hidden.Schedule.Activity.IsHidden = true;
        var cancelled = NewRun(room, "Cancelled", start.AddHours(6), start.AddHours(7));
        cancelled.Schedule.CancelledAt = new DateTimeOffset(start);
        var meetingOnly = NewRun(room, "Meeting point only", start.AddHours(8), start.AddHours(9)).Schedule;
        meetingOnly.Room = room;
        db.AddRange(
            carryIn,
            shared,
            hidden,
            NewRun(nonBookable, "Old inactive room reservation", start, end),
            cancelled,
            meetingOnly,
            NewRun(room, "Touches start", start.AddHours(-1), start),
            NewRun(room, "Touches end", end, end.AddHours(1)),
            NewRun(room, "Invalid times", start.AddHours(2), start.AddHours(2))
        );
        await db.SaveChangesAsync(Ct);

        // A live grant now requires a staff identity in the authorization service's own test database.
        using var viewer = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_view");
        using var identity = JsonDocument.Parse(await viewer.GetStringAsync("/api/auth/me", Ct));
        var viewerId = identity.RootElement.GetProperty("userId").GetString()!;
        var controller = new RoomUsageController(
            db,
            Options.Create(new ConventionOptions { Start = saturday.AddDays(-3), End = saturday.AddDays(2) }),
            TimeProvider.System,
            factory.Services.GetRequiredService<IAuthorizationService>()
        )
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, viewerId), new Claim("privilege", "activity_view")], "test")),
                },
            },
        };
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
                Assert.Equal(room.Id, row.RoomId);
                Assert.Equal(hidden.Schedule.EndTime, row.End);
                Assert.Null(row.ActivityId);
                Assert.Null(row.ActivityName);
                Assert.Null(row.TeamNumber);
                Assert.Null(row.ActivityType);
                Assert.Null(row.BookingId);
            }
        );

        controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim("privilege", "room_view")], "test")
        );
        var roomOnlyResult = await controller.Get(saturday, Ct);
        var roomOnly = Assert.IsType<RoomUsageDto>(Assert.IsType<OkObjectResult>(roomOnlyResult.Result).Value);
        Assert.Equal(
            page.Bookings.Select(row => (row.RoomId, row.Start, row.End)),
            roomOnly.Bookings.Select(row => (row.RoomId, row.Start, row.End))
        );
        Assert.All(roomOnly.Bookings, row =>
        {
            Assert.Null(row.ActivityId);
            Assert.Null(row.ActivityName);
            Assert.Null(row.TeamNumber);
            Assert.Null(row.ActivityType);
            Assert.Null(row.BookingId);
        });
    }

    [PostgresFact]
    public async Task BookingDetailsOnlyIncludeTheVisibleOccurrencesTeamsAndChosenNames()
    {
        await using var testDb = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(testDb.Options);
        var start = new DateTime(2027, 3, 27, 21, 0, 0, DateTimeKind.Utc);
        var room = new Room { Name = "A14" };
        var otherRoom = new Room { Name = "B21" };
        var booked = NewRun(room, "Shared session", start, start.AddHours(2));
        var sibling = new Run
        {
            Number = 2,
            Room = otherRoom,
            Schedule = booked.Schedule,
        };
        var hidden = NewRun(room, "Private", start, start.AddHours(2));
        hidden.Schedule.Activity.IsHidden = true;
        booked.Seats.Add(
            new RunSeat
            {
                SeatNumber = 1,
                Role = RunSeatRole.GameMaster,
                Participant = new Participant
                {
                    FirstName = "Registered",
                    LastName = "Name",
                    Nickname = "Chosen name",
                },
            }
        );
        sibling.Seats.Add(
            new RunSeat
            {
                SeatNumber = 1,
                Role = RunSeatRole.Player,
                Participant = new Participant { FirstName = "Other", LastName = "Player" },
            }
        );
        db.AddRange(booked, sibling, hidden);
        await db.SaveChangesAsync(Ct);

        var controller = new RoomUsageController(
            db,
            Options.Create(new ConventionOptions()),
            TimeProvider.System,
            factory.Services.GetRequiredService<IAuthorizationService>()
        );
        var result = await controller.GetBooking(booked.Id, Ct);
        var details = Assert.IsType<RoomUsageDetailsDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(1, details.SelectedTeamNumber);
        Assert.Collection(
            details.Teams,
            team =>
            {
                Assert.Equal("A14", team.RoomName);
                Assert.Equal(
                    new RoomUsageMemberDto("Chosen name", RunSeatRole.GameMaster),
                    Assert.Single(team.Members)
                );
            },
            team =>
            {
                Assert.Equal("B21", team.RoomName);
                Assert.Equal(new RoomUsageMemberDto("Other Player", RunSeatRole.Player), Assert.Single(team.Members));
            }
        );
        Assert.IsType<NotFoundResult>((await controller.GetBooking(hidden.Id, Ct)).Result);
        room.IsBookable = false;
        await db.SaveChangesAsync(Ct);
        Assert.IsType<NotFoundResult>((await controller.GetBooking(booked.Id, Ct)).Result);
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
