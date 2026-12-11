using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class ParticipantSheetPostgresTests
{
    [PostgresFact]
    public async Task SheetUsesOnlyCurrentAllocationsAndTheParticipantFacingMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new InfosysDbContext(database.Options);
        await db.Database.MigrateAsync(ct);
        var start = new DateTime(2027, 3, 25, 10, 0, 0, DateTimeKind.Utc);
        var day = DateOnly.FromDateTime(start);
        var participant = new Participant
        {
            FirstName = "Synthetic",
            Nickname = "Preview guest",
            Email = "test@example.invalid",
            AdminNote = "Internal",
            MessageToParticipant = "Meet at the information desk.",
            SleepingAreas = [SleepingArea.Regular],
        };
        var other = new Participant { FirstName = "Other synthetic participant" };
        var confirmed = new SignupSubmission
        {
            Participant = participant,
            Token = Guid.NewGuid().ToString("N"),
            ConfirmedAt = start,
        };
        var meetingRoom = new Room { Name = "Assembly room" };
        var runRoom = new Room { Name = "Play room" };
        var run = MakeRun("Assigned game", start, runRoom, meetingRoom);
        var cancelled = MakeRun("Cancelled game", start.AddHours(1), runRoom, meetingRoom);
        cancelled.Schedule.CancelledAt = start;
        var wish = MakeRun("Wish only", start.AddHours(2), runRoom, meetingRoom);
        var earlier = MakeRun("Earlier assigned game", start.AddHours(-2), runRoom);
        db.AddRange(confirmed,
            new RunSeat { Run = run, Participant = participant, Role = RunSeatRole.GameMaster, SeatNumber = 1 },
            new RunSeat { Run = earlier, Participant = participant, Role = RunSeatRole.Player, SeatNumber = 1 },
            new RunSeat { Run = cancelled, Participant = participant, Role = RunSeatRole.Player, SeatNumber = 1 },
            new RunSeat { Run = wish, Participant = other, Role = RunSeatRole.Player, SeatNumber = 1 },
            new ScheduleSignup { Participant = participant, Schedule = wish.Schedule, Role = RunSeatRole.Player },
            new ParticipantHeroAvailability { Participant = participant, Date = day, Period = HeroPeriod.Evening });
        await db.SaveChangesAsync(ct);

        var heroCategory = new HeroForceCategory { Name = "Synthetic stewarding" };
        db.HeroForceShiftParticipants.AddRange(
            new HeroForceShiftParticipant
            {
                ParticipantId = participant.Id,
                SignedUpAt = start,
                Shift = new HeroForceShift { Title = "Assigned shift", Category = heroCategory, StartTime = start, EndTime = start.AddHours(2) },
            },
            new HeroForceShiftParticipant
            {
                ParticipantId = other.Id,
                SignedUpAt = start,
                Shift = new HeroForceShift { Title = "Other participant's shift", Category = heroCategory, StartTime = start, EndTime = start.AddHours(2) },
            });

        var dish = new FoodType { Name = "Mad", NameEnglish = "Meal" };
        var otherDish = new FoodType { Name = "Other dish" };
        db.AddRange(
            new ParticipantFood { Participant = participant, FoodType = dish, Quantity = 2, Date = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) },
            new ParticipantFood { Participant = other, FoodType = otherDish, Quantity = 1, Date = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) },
            new FoodServing { Date = day, MealPeriod = MealPeriod.Lunch, StartsAt = new(12, 0), EndsAt = new(13, 30), FoodTypes = [dish] },
            new FoodServing { Date = day, MealPeriod = MealPeriod.Dinner, StartsAt = new(18, 0), EndsAt = new(19, 0), FoodTypes = [otherDish] },
            new FoodServing { Date = day.AddDays(1), MealPeriod = MealPeriod.Lunch, StartsAt = new(12, 0), EndsAt = new(13, 30), FoodTypes = [dish] },
            new ParticipantTicket { Participant = participant, TicketType = new() { Name = "Junior admission", Kind = TicketKind.Junior, Day = day, IsAllConvention = true } },
            new ParticipantTicket { Participant = participant, TicketType = new() { Name = "Overnight ticket", Kind = TicketKind.Sleeping, Day = day } },
            new ParticipantTicket { Participant = participant, TicketType = new() { Name = "Bus reservation", Kind = TicketKind.Bus, Day = day } },
            new ParticipantWearOrder
            {
                Participant = participant,
                WearPrice = new WearPrice
                {
                    WearType = new WearType { NameDanish = "Trøje", NameEnglish = "Shirt" },
                    ParticipantCategoryId = ParticipantCategory.ParticipantId,
                },
                Amount = 2,
                Attributes =
                [
                    new ParticipantWearOrderAttribute { Attribute = new WearAttribute { Kind = WearAttributeKind.Size, NameDanish = "Prøvestørrelse" } },
                ],
            });
        await db.SaveChangesAsync(ct);

        var controller = new ParticipantSheetController(db);
        var sheet = Assert.IsType<ParticipantSheetDto>((await controller.Get(participant.Id, ct)).Value);
        Assert.Equal("Preview guest", sheet.DisplayName);
        Assert.Equal("Meet at the information desk.", sheet.MessageToParticipant);
        Assert.Collection(sheet.Activities,
            activity =>
            {
                Assert.Equal("Earlier assigned game", activity.Title);
                Assert.Null(activity.MeetingRoom);
            },
            activity =>
            {
                Assert.Equal("Assigned game", activity.Title);
                Assert.Equal(RunSeatRole.GameMaster, activity.Role);
                Assert.Equal(2, activity.RunNumber);
                Assert.Equal(start, activity.StartsAt);
                Assert.Equal(start.AddHours(3), activity.EndsAt);
                Assert.Equal("Assembly room", activity.MeetingRoom);
                Assert.Equal("Play room", activity.RunRoom);
            });
        Assert.Equal("Assigned shift", Assert.Single(sheet.HeroShifts).Title);
        Assert.Equal(3, sheet.Tickets.Count);
        Assert.True(Assert.Single(sheet.Tickets, ticket => ticket.Group == "entrance").IsAllConvention);
        Assert.Equal(day, Assert.Single(sheet.Tickets, ticket => ticket.Group == "sleeping").Day);
        Assert.Equal("Bus reservation", Assert.Single(sheet.Tickets, ticket => ticket.Group == "other").Name);
        var meal = Assert.Single(sheet.Meals);
        Assert.Equal(("Meal", day, 2), (meal.NameEnglish, meal.Day, meal.Quantity));
        Assert.Equal(new SheetServingDto(new(12, 0), new(13, 30)), Assert.Single(meal.ServingWindows));
        var wear = Assert.Single(sheet.Wear);
        Assert.Equal(("Shirt", 2), (wear.NameEnglish, wear.Quantity));
        Assert.Equal("Prøvestørrelse", Assert.Single(wear.Variants).Name);

        // Fetch again after a schedule changes: this is a current preview, not a stored signup snapshot.
        run.Schedule.CancelledAt = start;
        await db.SaveChangesAsync(ct);
        var updated = Assert.IsType<ParticipantSheetDto>((await controller.Get(participant.Id, ct)).Value);
        Assert.Equal("Earlier assigned game", Assert.Single(updated.Activities).Title);
    }

    private static Run MakeRun(string title, DateTime start, Room runRoom, Room? meetingRoom = null) =>
        new()
        {
            Number = 2,
            Room = runRoom,
            Schedule = new Schedule
            {
                Activity = new Activity { Title = title },
                Room = meetingRoom,
                StartTime = start,
                EndTime = start.AddHours(3),
            },
        };
}
