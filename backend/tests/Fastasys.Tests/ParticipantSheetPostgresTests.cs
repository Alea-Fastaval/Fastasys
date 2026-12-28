using Fastasys.ApiService.Workflows.Participants;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public class ParticipantSheetPostgresTests
{
    [PostgresFact]
    public async Task SheetUsesOnlyCurrentAllocationsAndTheParticipantFacingMessage()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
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
                Shift = new HeroForceShift { Title = "Assigned shift", Category = heroCategory, StartTime = start, EndTime = start.AddHours(2), UsesTaskStart = true, MeetingPlace = "Steward desk" },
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

        var controller = new ParticipantSheetController(db, ParticipantModuleTestServices.Resolve<ILodgingReadFacts>(db, Options.Create(new ConventionOptions())), ParticipantModuleTestServices.Resolve<Fastasys.ApiService.Modules.HeroForce.Contracts.IHeroShiftFacts>(db));
        var sheet = Assert.IsType<ParticipantSheetDto>((await controller.Get(participant.Id, ct)).Value);
        Assert.Equal("Preview guest", sheet.DisplayName);
        Assert.False(sheet.IsBasedOnStaffCheckIn);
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
        var heroShift = Assert.Single(sheet.HeroShifts);
        Assert.Equal("Assigned shift", heroShift.Title);
        Assert.Equal(start.AddMinutes(-15), heroShift.Arrival);
        Assert.Equal("Steward desk", heroShift.MeetingPlace);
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
        db.HeroForceShiftParticipants.Remove(await db.HeroForceShiftParticipants.SingleAsync(row => row.ParticipantId == participant.Id, ct));
        await db.SaveChangesAsync(ct);
        var updated = Assert.IsType<ParticipantSheetDto>((await controller.Get(participant.Id, ct)).Value);
        Assert.Equal("Earlier assigned game", Assert.Single(updated.Activities).Title);
        Assert.Empty(updated.HeroShifts);
    }

    [PostgresFact]
    public async Task StaffCheckInCanUnlockThePreviewWithoutARecordButNotForDraftsOrAfterUndo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var time = new DateTime(2027, 3, 25, 10, 0, 0, DateTimeKind.Utc);
        var attendee = new Participant { FirstName = "Staff-created guest", Email = "synthetic@example.invalid" };
        var incomplete = new Participant { FirstName = "Draft guest" };
        var legacyNoShow = new Participant { FirstName = "Guest with a legacy no-show flag", CheckedInAt = time, IsNoShow = true };
        var annulled = new Participant { FirstName = "Cancelled guest", CheckedInAt = time, IsAnnulled = true };
        var unlinkedDraft = new SignupSubmission
        {
            Token = Guid.NewGuid().ToString("N"),
            Data = """{"personal":{"email":"synthetic@example.invalid"}}""",
        };
        var linkedDraft = new SignupSubmission { Token = Guid.NewGuid().ToString("N"), Participant = incomplete };
        var allocatedRun = MakeRun("Actual allocation", time, new Room { Name = "Synthetic room" });
        db.AddRange(attendee, legacyNoShow, annulled, unlinkedDraft, linkedDraft,
            new RunSeat { Run = allocatedRun, Participant = attendee, Role = RunSeatRole.Player, SeatNumber = 1 });
        await db.SaveChangesAsync(ct);

        var sheet = new ParticipantSheetController(db, ParticipantModuleTestServices.Resolve<ILodgingReadFacts>(db, Options.Create(new ConventionOptions())), ParticipantModuleTestServices.Resolve<Fastasys.ApiService.Modules.HeroForce.Contracts.IHeroShiftFacts>(db));
        var checkIn = new CheckInController(new RecordArrival(db, Options.Create(new ConventionOptions()),
            TimeProvider.System, ParticipantModuleTestServices.Resolve<IArrivalFacts>(db), new ParticipantCoreTestServices(db), new CheckInChangeSpy()), NullLogger<CheckInController>.Instance);
        Assert.IsType<NotFoundResult>((await sheet.Get(attendee.Id, ct)).Result);
        Assert.True(Assert.IsType<ParticipantSheetDto>((await sheet.Get(legacyNoShow.Id, ct)).Value).IsBasedOnStaffCheckIn);
        Assert.IsType<NotFoundResult>((await sheet.Get(annulled.Id, ct)).Result);

        Assert.IsType<OkObjectResult>((await checkIn.CheckInParticipant(attendee.Id, new(), ct)).Result);
        var preview = Assert.IsType<ParticipantSheetDto>((await sheet.Get(attendee.Id, ct)).Value);
        Assert.True(preview.IsBasedOnStaffCheckIn);
        Assert.Equal("Actual allocation", Assert.Single(preview.Activities).Title);
        Assert.Null(unlinkedDraft.ParticipantId);
        Assert.Null(unlinkedDraft.ConfirmedAt);
        Assert.False(await db.SignupSubmissions.AnyAsync(s => s.ParticipantId == attendee.Id, ct));

        Assert.IsType<OkObjectResult>((await checkIn.CheckInParticipant(incomplete.Id, new(), ct)).Result);
        Assert.IsType<NotFoundResult>((await sheet.Get(incomplete.Id, ct)).Result);
        Assert.Null(linkedDraft.ConfirmedAt);

        Assert.IsType<OkObjectResult>((await checkIn.Undo(new(attendee.Id.ToString()), ct)).Result);
        Assert.IsType<NotFoundResult>((await sheet.Get(attendee.Id, ct)).Result);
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
