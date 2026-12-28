using Fastasys.ApiService.Modules.Activities.Wishes;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fastasys.Tests;

// Pins the previous system deltager/updatetilmelding (ParticipantModel::updateTilmeldinger) and the Aktivitetstilmeldinger row
// dialog (updateSchedule, updateSignupPriorities, removeParticipantSchedule, findConflictingSchedules), with the fixes
// agreed on 2026-11-13.
public class ParticipantSignupsControllerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Wednesday 24 March 2027 at the given UTC hour
    private static DateTime Wednesday(int hour) => new(2027, 3, 24, hour, 0, 0, DateTimeKind.Utc);

    private static ParticipantSignupsController CreateController(FastasysDbContext db) =>
        new(db, NullLogger<ParticipantSignupsController>.Instance, new ActivityWishTestServices(db));

    private static T Ok<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<ObjectResult>(result.Result).Value);

    private static string? Reason(object? result) =>
        Assert.IsAssignableFrom<ObjectResult>(result).Value?.GetType().GetProperty("reason")?.GetValue(Assert.IsAssignableFrom<ObjectResult>(result).Value) as string;

    // An activity (id) with one schedule (id * 10) of 4 hours from the given start
    private static void AddGame(FastasysDbContext db, int id, string title, DateTime start, int gameMasters = 1, bool canSignUp = true) =>
        db.AddRange(
            new Activity { Id = id, Title = title, TitleEnglish = $"{title} (en)", GameMastersPerTeam = gameMasters, MaxPlayersPerTeam = 5, CanSignUp = canSignUp },
            new Schedule { Id = id * 10, ActivityId = id, StartTime = start, EndTime = start.AddHours(4) });

    private static ScheduleSignup Wish(int scheduleId, RunSeatRole role, int priority, int participantId = 1) =>
        new() { ParticipantId = participantId, ScheduleId = scheduleId, Role = role, Priority = priority };

    private static async Task<FastasysDbContext> SeedAsync(PostgresTestDatabase database, Action<FastasysDbContext> setup, bool locked = false)
    {
        var db = new FastasysDbContext(database.Options);
        db.Participants.Add(new Participant { Id = 1, FirstName = "Testa", LastName = "Testesen", IsActivityLocked = locked });
        db.Participants.Add(new Participant { Id = 2, FirstName = "Anden", LastName = "Deltager" });
        setup(db);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return db;
    }

    private static async Task<List<(int ScheduleId, RunSeatRole Role, int Priority)>> WishesAsync(FastasysDbContext db, int participantId = 1) =>
        (await db.ScheduleSignups.AsNoTracking().Where(s => s.ParticipantId == participantId).ToListAsync(Ct))
        .Select(s => (s.ScheduleId, s.Role, s.Priority))
        .OrderBy(s => s.ScheduleId).ThenBy(s => s.Role)
        .ToList();

    // --- The edit page's data ---

    [PostgresFact]
    public async Task Get_ListsTheWishesByStartAndTheActivitiesThatCanBeSignedUpFor()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 2, "Sent", Wednesday(18));
            AddGame(d, 1, "Tidligt", Wednesday(8));
            AddGame(d, 3, "Lukket", Wednesday(12), canSignUp: false);
            AddGame(d, 4, "Uden spilledere", Wednesday(12), gameMasters: 0);
            AddGame(d, 5, "Lukket, ikke ønsket", Wednesday(12), canSignUp: false);
            // The previous system signup's "SL + 1. prioritet": a game master wish with priority 0 and a player wish with 1
            d.ScheduleSignups.AddRange(Wish(20, RunSeatRole.Player, 2), Wish(10, RunSeatRole.Player, 1), Wish(10, RunSeatRole.GameMaster, 0), Wish(30, RunSeatRole.Player, 3));
        });

        var page = Ok(await CreateController(db).Get(1));

        Assert.Equal(
            new[]
            {
                new ParticipantActivitySignupDto(1, "Tidligt", "Tidligt (en)", 10, Wednesday(8), Wednesday(12), 0, RunSeatRole.GameMaster),
                new ParticipantActivitySignupDto(1, "Tidligt", "Tidligt (en)", 10, Wednesday(8), Wednesday(12), 1, RunSeatRole.Player),
                new ParticipantActivitySignupDto(3, "Lukket", "Lukket (en)", 30, Wednesday(12), Wednesday(16), 3, RunSeatRole.Player),
                new ParticipantActivitySignupDto(2, "Sent", "Sent (en)", 20, Wednesday(18), Wednesday(22), 2, RunSeatRole.Player),
            },
            page.Signups);
        // In id order. "Lukket" can't be signed up for, but a wish is on it, so the dialog can offer its schedules.
        Assert.Equal([1, 2, 3, 4], page.Activities.Select(a => a.Id));
        Assert.False(page.Activities.Single(a => a.Id == 3).CanSignUp);
        Assert.False(page.Activities.Single(a => a.Id == 4).HasGameMasters);
        Assert.Equal(new SignupScheduleOptionDto(10, Wednesday(8), Wednesday(12)), Assert.Single(page.Activities[0].Schedules));
    }

    [PostgresFact]
    public async Task Get_RefusesAnUnknownOrActivityLockedParticipant()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var locked = await SeedAsync(database, _ => { }, locked: true);

        var unknown = (await CreateController(locked).Get(99)).Result;
        var refused = (await CreateController(locked).Get(1)).Result;

        Assert.IsType<NotFoundObjectResult>(unknown);
        Assert.IsType<ConflictObjectResult>(refused);
        Assert.Equal("locked", Reason(refused));
    }

    // --- The edit page's "Opdater" ---

    [PostgresFact]
    public async Task Update_ReplacesTheWishesAndSavesNewPrioritiesForKeptOnes()
    {
        // Fixed: the previous system kept a kept wish's old priority
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Beholdes", Wednesday(8));
            AddGame(d, 2, "Fjernes", Wednesday(12));
            AddGame(d, 3, "Tilføjes", Wednesday(18));
            d.ScheduleSignups.AddRange(Wish(10, RunSeatRole.Player, 1), Wish(20, RunSeatRole.Player, 2), Wish(30, RunSeatRole.Player, 1, participantId: 2));
        });

        var result = await CreateController(db).Update(1, new UpdateParticipantSignupsDto(
        [
            new ParticipantSignupChoiceDto(10, RunSeatRole.Player, 3),
            new ParticipantSignupChoiceDto(30, RunSeatRole.GameMaster, 1),
            new ParticipantSignupChoiceDto(30, RunSeatRole.Player, 2),
        ]));

        Assert.IsType<NoContentResult>(result);
        Assert.Equal([(10, RunSeatRole.Player, 3), (30, RunSeatRole.Player, 2), (30, RunSeatRole.GameMaster, 1)], await WishesAsync(db));
        Assert.Equal([(30, RunSeatRole.Player, 1)], await WishesAsync(db, participantId: 2));
    }

    [PostgresFact]
    public async Task Update_RefusesTheSameScheduleAndRoleTwice()
    {
        // Fixed: the previous system's page could add the same schedule twice
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d => AddGame(d, 1, "Spil", Wednesday(8)));

        var result = await CreateController(db).Update(1, new UpdateParticipantSignupsDto(
            [new ParticipantSignupChoiceDto(10, RunSeatRole.Player, 1), new ParticipantSignupChoiceDto(10, RunSeatRole.Player, 2)]));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(await WishesAsync(db));
    }

    [PostgresFact]
    public async Task Update_RefusesANewGameMasterWishForAnActivityWithoutGameMasters()
    {
        // Fixed: the previous system's DeltagereTilmeldinger::setTilmelding dropped it silently
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Uden spilledere", Wednesday(8), gameMasters: 0);
            AddGame(d, 2, "Ændret siden", Wednesday(12), gameMasters: 0);
            d.ScheduleSignups.Add(Wish(20, RunSeatRole.GameMaster, 0));
        });
        var controller = CreateController(db);

        var refused = await controller.Update(1, new UpdateParticipantSignupsDto([new ParticipantSignupChoiceDto(10, RunSeatRole.GameMaster, 1)]));
        // A game master wish the participant already has is kept, even if the activity no longer has game masters
        var kept = await controller.Update(1, new UpdateParticipantSignupsDto([new ParticipantSignupChoiceDto(20, RunSeatRole.GameMaster, 0)]));

        Assert.Equal("noGameMasters", Reason(refused));
        Assert.IsType<NoContentResult>(kept);
        Assert.Equal([(20, RunSeatRole.GameMaster, 0)], await WishesAsync(db));
    }

    [PostgresTheory]
    [InlineData(RunSeatRole.Player, 0)]
    [InlineData(RunSeatRole.Player, 5)]
    [InlineData((RunSeatRole)7, 1)]
    public async Task Update_RefusesInvalidPrioritiesAndRoles(RunSeatRole role, int priority)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d => AddGame(d, 1, "Spil", Wednesday(8)));

        var result = await CreateController(db).Update(1, new UpdateParticipantSignupsDto([new ParticipantSignupChoiceDto(10, role, priority)]));

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [PostgresFact]
    public async Task Update_RefusesAnActivityLockedParticipantAndAnUnknownSchedule()
    {
        await using var lockedDatabase = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var lockedDb = await SeedAsync(lockedDatabase,
            d =>
            {
                AddGame(d, 1, "Spil", Wednesday(8));
                d.ScheduleSignups.Add(Wish(10, RunSeatRole.Player, 1));
            },
            locked: true);
        await using var openDatabase = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var openDb = await SeedAsync(openDatabase, d => AddGame(d, 1, "Spil", Wednesday(8)));

        // Fixed: the previous system only hid the link; the page itself didn't check the lock
        var locked = await CreateController(lockedDb).Update(1, new UpdateParticipantSignupsDto([]));
        var unknown = await CreateController(openDb).Update(1, new UpdateParticipantSignupsDto([new ParticipantSignupChoiceDto(99, RunSeatRole.Player, 1)]));

        Assert.Equal("locked", Reason(locked));
        Assert.Single(await WishesAsync(lockedDb));
        Assert.IsType<BadRequestObjectResult>(unknown);
    }

    [PostgresFact]
    public async Task Update_WithAnEmptyListRemovesEveryWish()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.ScheduleSignups.AddRange(Wish(10, RunSeatRole.Player, 1), Wish(10, RunSeatRole.GameMaster, 0));
        });

        await CreateController(db).Update(1, new UpdateParticipantSignupsDto([]));

        Assert.Empty(await WishesAsync(db));
    }

    // --- The row dialog ---

    [PostgresFact]
    public async Task UpdateOne_ChangesThePriorityAndReportsNoConflict()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.ScheduleSignups.Add(Wish(10, RunSeatRole.Player, 1));
        });

        var result = Ok(await CreateController(db).UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(10, RunSeatRole.Player, 3)));

        Assert.Equal("fine", result.Status);
        Assert.Equal([(10, RunSeatRole.Player, 3)], await WishesAsync(db));
    }

    [PostgresFact]
    public async Task UpdateOne_GivesAGameMasterWishPriorityOne()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.ScheduleSignups.Add(Wish(10, RunSeatRole.Player, 3));
        });

        await CreateController(db).UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(10, RunSeatRole.GameMaster, 3));

        Assert.Equal([(10, RunSeatRole.GameMaster, 1)], await WishesAsync(db));
    }

    [PostgresFact]
    public async Task UpdateOne_MovesTheWishToAnotherSchedule()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.Schedules.Add(new Schedule { Id = 11, ActivityId = 1, StartTime = Wednesday(18), EndTime = Wednesday(22) });
            d.ScheduleSignups.Add(Wish(10, RunSeatRole.Player, 2));
        });

        await CreateController(db).UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(11, RunSeatRole.Player, 2));

        Assert.Equal([(11, RunSeatRole.Player, 2)], await WishesAsync(db));
    }

    [PostgresFact]
    public async Task UpdateOne_RefusesToMoveOntoAWishTheParticipantAlreadyHas()
    {
        // The previous system: "Kan ikke flytte afvikling - deltageren er allerede tilmeldt afviklingen der flyttes til"
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.Schedules.Add(new Schedule { Id = 11, ActivityId = 1, StartTime = Wednesday(18), EndTime = Wednesday(22) });
            d.ScheduleSignups.AddRange(Wish(10, RunSeatRole.Player, 1), Wish(11, RunSeatRole.Player, 2));
        });

        var result = (await CreateController(db).UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(11, RunSeatRole.Player, 1))).Result;

        Assert.Equal("alreadySignedUp", Reason(result));
        Assert.Equal([(10, RunSeatRole.Player, 1), (11, RunSeatRole.Player, 2)], await WishesAsync(db));
    }

    [PostgresFact]
    public async Task UpdateOne_ChangesOnlyTheWishWithThatRole()
    {
        // Fixed: with a game master and a player wish on the same schedule, the previous system's UPDATE hit both
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.ScheduleSignups.AddRange(Wish(10, RunSeatRole.GameMaster, 0), Wish(10, RunSeatRole.Player, 1));
        });

        await CreateController(db).UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(10, RunSeatRole.Player, 2));

        Assert.Equal([(10, RunSeatRole.Player, 2), (10, RunSeatRole.GameMaster, 0)], await WishesAsync(db));
    }

    [PostgresFact]
    public async Task UpdateOne_RefusesAMissingWishAndAnActivityLockedParticipant()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.ScheduleSignups.Add(Wish(10, RunSeatRole.GameMaster, 1, participantId: 2));
        });
        var controller = CreateController(db);

        var missing = (await controller.UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(10, RunSeatRole.Player, 1))).Result;

        Assert.IsType<NotFoundObjectResult>(missing);
        Assert.Equal("notSignedUp", Reason(missing));

        var participant = await db.Participants.SingleAsync(p => p.Id == 2, Ct);
        participant.IsActivityLocked = true;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        // Fixed: the previous system's dialog ignored the lock
        var locked = (await controller.UpdateOne(2, 10, RunSeatRole.GameMaster, new UpdateSignupDto(10, RunSeatRole.GameMaster, 1))).Result;

        Assert.Equal("locked", Reason(locked));
    }

    [PostgresFact]
    public async Task UpdateOne_ReportsAConflictWhenTwoPlayerWishesAtTheSameTimeShareAPriority()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Ændres", Wednesday(8));
            AddGame(d, 2, "Samtidig", Wednesday(10));
            AddGame(d, 3, "Senere", Wednesday(18));
            d.ScheduleSignups.AddRange(Wish(10, RunSeatRole.Player, 2), Wish(20, RunSeatRole.Player, 1), Wish(30, RunSeatRole.Player, 1));
        });

        var result = Ok(await CreateController(db).UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(10, RunSeatRole.Player, 1)));

        Assert.Equal("conflict", result.Status);
        // The wishes at the same time, the later one is not included
        Assert.Equal([10, 20], result.Conflicts.Select(c => c.ScheduleId).Order());
    }

    [PostgresFact]
    public async Task UpdateOne_LeavesTouchingSchedulesGameMasterWishesAndPriorityFourOutOfTheConflictCheck()
    {
        // Fixed: the previous system used BETWEEN, so schedules that only touch counted, and it counted game master wishes too
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Ændres", Wednesday(8));
            AddGame(d, 2, "Lige efter", Wednesday(12));
            AddGame(d, 3, "Samtidig som spilleder", Wednesday(9));
            AddGame(d, 4, "Samtidig, prioritet 4", Wednesday(10));
            d.ScheduleSignups.AddRange(
                Wish(10, RunSeatRole.Player, 2),
                Wish(20, RunSeatRole.Player, 1),
                Wish(30, RunSeatRole.GameMaster, 1),
                Wish(40, RunSeatRole.Player, 4));
        });
        var controller = CreateController(db);

        var first = Ok(await controller.UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(10, RunSeatRole.Player, 1)));
        var fourth = Ok(await controller.UpdateOne(1, 10, RunSeatRole.Player, new UpdateSignupDto(10, RunSeatRole.Player, 4)));

        Assert.Equal("fine", first.Status);
        Assert.Equal("fine", fourth.Status);
    }

    [PostgresFact]
    public async Task UpdatePriorities_GivesThePlayerWishesOneTwoThreeAndThenFour()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            for (var id = 1; id <= 5; id++) AddGame(d, id, $"Spil {id}", Wednesday(8));
            d.ScheduleSignups.AddRange(
                Wish(10, RunSeatRole.Player, 1),
                Wish(20, RunSeatRole.Player, 1),
                Wish(30, RunSeatRole.Player, 1),
                Wish(40, RunSeatRole.Player, 1),
                Wish(50, RunSeatRole.Player, 1),
                Wish(50, RunSeatRole.GameMaster, 0));
        });

        var result = await CreateController(db).UpdatePriorities(1, new SignupPrioritiesDto([50, 30, 10, 20, 40]));

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(
            [(10, RunSeatRole.Player, 3), (20, RunSeatRole.Player, 4), (30, RunSeatRole.Player, 2), (40, RunSeatRole.Player, 4), (50, RunSeatRole.Player, 1), (50, RunSeatRole.GameMaster, 0)],
            await WishesAsync(db));
    }

    [PostgresFact]
    public async Task UpdatePriorities_RefusesAnEmptyListAndSchedulesWithoutAPlayerWish()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.ScheduleSignups.Add(Wish(10, RunSeatRole.GameMaster, 0));
        });
        var controller = CreateController(db);

        Assert.IsType<BadRequestObjectResult>(await controller.UpdatePriorities(1, new SignupPrioritiesDto([])));
        Assert.IsType<NotFoundObjectResult>(await controller.UpdatePriorities(1, new SignupPrioritiesDto([10])));
    }

    [PostgresFact]
    public async Task Delete_RemovesOnlyTheWishWithThatRole()
    {
        // Fixed: the previous system removed "the first" wish it found on the schedule
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.ScheduleSignups.AddRange(Wish(10, RunSeatRole.GameMaster, 0), Wish(10, RunSeatRole.Player, 1));
        });
        var controller = CreateController(db);

        var deleted = await controller.Delete(1, 10, RunSeatRole.GameMaster);
        var missing = await controller.Delete(1, 10, RunSeatRole.GameMaster);

        Assert.IsType<NoContentResult>(deleted);
        Assert.IsType<NotFoundObjectResult>(missing);
        Assert.Equal([(10, RunSeatRole.Player, 1)], await WishesAsync(db));
    }

    [PostgresFact]
    public async Task Delete_RefusesAnActivityLockedParticipant()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.ScheduleSignups.Add(Wish(10, RunSeatRole.Player, 1));
        }, locked: true);

        var result = await CreateController(db).Delete(1, 10, RunSeatRole.Player);

        Assert.Equal("locked", Reason(result));
        Assert.Single(await WishesAsync(db));
    }
}
