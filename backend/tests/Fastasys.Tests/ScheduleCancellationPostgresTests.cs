using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Modules.Activities.Wishes;
using Fastasys.ApiService.Modules.Activities.Seats;
using Fastasys.ApiService.Modules.Activities.Runs;
using Fastasys.ApiService.Modules.Activities.Schedules;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Tests.testHelpers;
using ActivitiesDbContext = Fastasys.Modules.Activities.Persistence.ActivitiesDbContext;
using System.Data.Common;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Fastasys.Tests;

public class ScheduleCancellationPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    // The migration before the karma settings and schedule cancellation
    private const string PreviousMigration = "20261121115314_WidenNickname";

    // The karma settings and schedule cancellation, with both IsCancelled and CancelledAt
    private const string KarmaMigration = "20261121144130_AddKarmaSettingsAndScheduleCancellation";

    [PostgresFact]
    public async Task MigrationPreservesRecords_AndCancellationSerializesWithNewAllocations()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await VerifyAsync(database);
    }

    [PostgresFact]
    public async Task SeatCreationValidatesSeatsCommittedWhileWaitingForTheScheduleLock()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var participant = new Participant { FirstName = "Last seat" };
        var waiting = new Participant { FirstName = "Waiting" };
        var run = new Run
        {
            Schedule = new Schedule
            {
                Activity = new Activity { Title = "One player", MaxPlayersPerTeam = 1 },
                StartTime = new DateTime(2027, 3, 24, 9, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2027, 3, 24, 13, 0, 0, DateTimeKind.Utc),
            },
            Room = new Room { Name = "Test room" },
            Number = 1,
        };
        db.AddRange(run, participant, waiting);
        await db.SaveChangesAsync(Ct);

        await using var reservation = await ScheduleWriteLock.AcquireAsync(db, run.ScheduleId);
        db.RunSeats.Add(
            new RunSeat
            {
                RunId = run.Id,
                SeatNumber = 1,
                ParticipantId = participant.Id,
            }
        );
        await db.SaveChangesAsync(Ct);
        var signal = new LockAttempt();
        await using var allocating = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>(database.Options).AddInterceptors(signal).Options
        );
        var request = new RunsController(
            allocating,
            NullLogger<RunsController>.Instance,
            new KarmaService(allocating),
            TestRoomFacts.Booking(allocating), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(allocating), new ActivityRunTestServices(allocating)).CreateSeat(run.Id, new(waiting.Id, RunSeatRole.Player));
        await signal.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(request.IsCompleted);
        await reservation!.CommitAsync(Ct);

        var conflict = Assert.IsType<ConflictObjectResult>(
            (await request.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Result
        );
        Assert.Contains("cannot use more players", conflict.Value!.ToString());
        Assert.Equal(participant.Id, (await db.RunSeats.SingleAsync(Ct)).ParticipantId);
    }

    [PostgresFact]
    public async Task BulkSeatChangeRefusesWhileSignupOwnsParticipantRow()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var participant = new Participant { FirstName = "Participant editing signup" };
        var run = new Run
        {
            Schedule = new Schedule
            {
                Activity = new Activity { Title = "Ordinary game", MaxPlayersPerTeam = 5 },
                StartTime = new DateTime(2027, 3, 24, 9, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2027, 3, 24, 13, 0, 0, DateTimeKind.Utc),
            },
            Room = new Room { Name = "Test room" },
            Number = 1,
        };
        db.AddRange(run, participant);
        await db.SaveChangesAsync(Ct);
        await using var signup = await db.Database.BeginTransactionAsync(Ct);
        await db.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM participants WHERE "Id" = {participant.Id} FOR UPDATE""").ToListAsync(Ct);
        await using var other = new FastasysDbContext(database.Options);
        var staff = new ParticipantSeatsController(other, NullLogger<ParticipantSeatsController>.Instance,
            ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(other), new ActivityRunTestServices(other));
        var request = new UpdateParticipantSeatsDto([new(run.Id, RunSeatRole.Player)]);
        var refused = Assert.IsType<ConflictObjectResult>((await staff.Update(participant.Id, request).WaitAsync(TimeSpan.FromSeconds(10), Ct)).Result);
        Assert.Contains("review_required", refused.Value!.ToString());
        Assert.Empty(await db.RunSeats.ToListAsync(Ct));
        await signup.CommitAsync(Ct);
        var result = Assert.IsType<OkObjectResult>((await staff.Update(participant.Id, request)).Result);
        Assert.True(Assert.IsType<UpdateParticipantSeatsResultDto>(result.Value).IsChanged);
        Assert.Equal(participant.Id, (await db.RunSeats.SingleAsync(Ct)).ParticipantId);
    }

    [PostgresFact]
    public async Task RoomUpdateReturnsNotFoundIfRunIsDeletedWhileWaitingForTheScheduleLock()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = new Run
        {
            Schedule = new Schedule
            {
                Activity = new Activity { Title = "Deleted run" },
                StartTime = new DateTime(2027, 3, 24, 9, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2027, 3, 24, 13, 0, 0, DateTimeKind.Utc),
            },
            Room = new Room { Name = "Test room" },
            Number = 1,
        };
        db.Add(run);
        await db.SaveChangesAsync(Ct);

        await using var deletion = await ScheduleWriteLock.AcquireAsync(db, run.ScheduleId);
        var signal = new LockAttempt();
        await using var updating = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>(database.Options).AddInterceptors(signal).Options
        );
        var request = new RunsController(
            updating,
            NullLogger<RunsController>.Instance,
            new KarmaService(updating),
            TestRoomFacts.Booking(updating), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(updating), new ActivityRunTestServices(updating)).Update(run.Id, new(run.RoomId));
        await signal.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(request.IsCompleted);
        db.Remove(run);
        await db.SaveChangesAsync(Ct);
        await deletion!.CommitAsync(Ct);
        Assert.IsType<NotFoundObjectResult>((await request.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Result);
    }

    // Every query used IsCancelled, so when the flag is dropped a row whose two columns disagree keeps the state the
    // flag gave it. A cancellation without a time gets the migration's time.
    [PostgresFact]
    public async Task RemovingIsCancelled_KeepsTheStateTheFlagGave()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(KarmaMigration, Ct);
        var activityId = await AddHistoricalActivityAsync(db, "Disagreeing columns", KarmaType.None, 0);
        var start = new DateTime(2027, 3, 24, 9, 0, 0, DateTimeKind.Utc);
        var cancelledAt = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO schedule ("ActivityId", "StartTime", "EndTime", "IsCancelled", "CancelledAt") VALUES
                ({activityId}, {start}, {start.AddHours(1)}, true, {cancelledAt}),
                ({activityId}, {start.AddHours(1)}, {start.AddHours(2)}, true, NULL),
                ({activityId}, {start.AddHours(2)}, {start.AddHours(3)}, false, {cancelledAt}),
                ({activityId}, {start.AddHours(3)}, {start.AddHours(4)}, false, NULL)
            """,
            Ct
        );
        var before = DateTimeOffset.UtcNow;

        await migrator.MigrateAsync(cancellationToken: Ct);

        var states = await db
            .Schedules.AsNoTracking()
            .OrderBy(s => s.StartTime)
            .Select(s => s.CancelledAt)
            .ToListAsync(Ct);
        Assert.Equal(cancelledAt, states[0]);
        Assert.NotNull(states[1]);
        Assert.InRange(states[1]!.Value, before.AddSeconds(-1), DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Null(states[2]);
        Assert.Null(states[3]);
    }

    // Use only columns present at the historical migration targets, not the current EF model.
    private static async Task<int> AddHistoricalActivityAsync(
        FastasysDbContext db, string title, KarmaType karmaType, int maxPlayers
    )
    {
        var ids = await db.Database.SqlQuery<int>(
            $"""
            INSERT INTO activities (
                "Title", "TitleEnglish", "Author", "Type", "DescriptionDanish", "DescriptionEnglish",
                "TeaserDanish", "TeaserEnglish", "Note", "DurationHours", "MinPlayersPerTeam",
                "MaxPlayersPerTeam", "GameMastersPerTeam", "Price", "MaxSignups", "CanSignUp",
                "IsHidden", "IsRoomExclusive", "IsTimeExclusive", "IsReplayable", "PlayerLanguage",
                "GameMasterLanguage", "KarmaType", "AutoSignupCategory", "WordPressId", "UpdatedAt"
            ) VALUES (
                {title}, '', '', 'BoardGame', '', '', '', '', '', 0, 0,
                {maxPlayers}, 0, 0, 0, true, false, true, true, false, 'Danish',
                'Danish', {(int)karmaType}, 'None', 0, CURRENT_TIMESTAMP
            )
            RETURNING "Id" AS "Value"
            """
        ).ToListAsync(Ct);
        return ids.Single();
    }

    private static async Task VerifyAsync(PostgresTestDatabase database)
    {
        var options = database.Options;
        await using var activities = new ActivitiesDbContext(database.ActivitiesOptions);
        var activitiesMigrator = activities.GetService<IMigrator>();
        await using var db = new FastasysDbContext(options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, Ct);
        // Write the fixture against the historical schema, not the current Participant EF model.
        async Task<Participant> AddHistoricalParticipantAsync(string firstName)
        {
            var ids = await db
                .Database.SqlQuery<int>(
                    $"""
                    INSERT INTO participants
                        ("FirstName", "LastName", "Email", "PhoneNumber", "AddressLine1", "ZipCode", "City", "CreatedAt")
                    VALUES ({firstName}, '', '', '', '', '', '', CURRENT_TIMESTAMP)
                    RETURNING "Id" AS "Value"
                    """
                )
                .ToListAsync(Ct);
            return new Participant { Id = ids.Single(), FirstName = firstName };
        }

        var participant = await AddHistoricalParticipantAsync("Original");
        var other = await AddHistoricalParticipantAsync("New signup");
        // The current Room entity includes columns added after this historical migration.
        var roomIds = await db
            .Database.SqlQuery<int>(
                $"""
                INSERT INTO "Rooms" ("Name", "Location", "Capacity", "Description")
                VALUES ('Cancellation test room', '', 0, '')
                RETURNING "Id" AS "Value"
                """
            )
            .ToListAsync(Ct);
        var roomId = roomIds.Single();
        var activityId = await AddHistoricalActivityAsync(db, "Cancellation test", KarmaType.Big, 4);
        var start = new DateTime(2027, 3, 24, 9, 0, 0, DateTimeKind.Utc);
        var end = start.AddHours(4);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO schedule ("ActivityId", "StartTime", "EndTime") VALUES ({activityId}, {start}, {end})
            """,
            Ct
        );
        var scheduleId = await db
            .Database.SqlQuery<int>(
                $"""
                SELECT "Id" AS "Value" FROM schedule WHERE "ActivityId" = {activityId}
                """
            )
            .SingleAsync(Ct);
        // The signup and run tables are unchanged by the migration, so the current model can write them
        db.ScheduleSignups.Add(
            new ScheduleSignup
            {
                ParticipantId = participant.Id,
                ScheduleId = scheduleId,
                Role = RunSeatRole.Player,
                Priority = 1,
            }
        );
        var run = new Run
        {
            ScheduleId = scheduleId,
            RoomId = roomId,
            Number = 1,
        };
        run.Seats.Add(new RunSeat { ParticipantId = participant.Id, SeatNumber = 1 });
        db.Add(run);
        await db.SaveChangesAsync(Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);
        await activitiesMigrator.MigrateAsync(cancellationToken: Ct);
        var schedule = await db.Schedules.AsNoTracking().SingleAsync(Ct);
        Assert.Null(schedule.CancelledAt);
        var migrated = await db.Activities.AsNoTracking().SingleAsync(a => a.Id == activityId, Ct);
        Assert.Empty(migrated.ContentWarningsDanish);
        Assert.Empty(migrated.ContentWarningsEnglish);
        Assert.False(db.Database.HasPendingModelChanges());
        var defaults = await db.ActivitySettings.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(ActivitySettings.SingletonId, defaults.Id);
        Assert.Equal(7, defaults.SmallKarma);
        Assert.Equal(0, defaults.MediumKarma);
        Assert.Equal(10, defaults.BigKarma);
        Assert.Equal(1, (await db.ScheduleSignups.AsNoTracking().SingleAsync(Ct)).Priority);

        async Task<ScheduleDto> Change(bool cancelled)
        {
            await using var context = new FastasysDbContext(options);
            var action = await new ActivitiesController(
                context,
                NullLogger<ActivitiesController>.Instance,
                new KarmaService(context),
                TestRoomFacts.Booking(context), ParticipantModuleTestServices.Resolve<IActivityScheduleReferences>(context), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(context), ActivityModuleTestServices.Catalog(context), ActivityModuleTestServices.Schedules(context)).SetCancellation(activityId, scheduleId, new(cancelled));
            return Assert.IsType<ScheduleDto>(Assert.IsType<OkObjectResult>(action.Result).Value);
        }

        Assert.True((await Change(true)).IsCancelled);
        Assert.Equal(0, (await new KarmaService(db).CalculateAsync([participant.Id], Ct))[participant.Id]);
        var preserved = await db.ScheduleSignups.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(participant.Id, preserved.ParticipantId);
        Assert.Equal(1, preserved.Priority);
        Assert.Single(await db.RunSeats.AsNoTracking().ToListAsync(Ct));
        Assert.False((await Change(false)).IsCancelled);
        Assert.Equal(-2, (await new KarmaService(db).CalculateAsync([participant.Id], Ct))[participant.Id]);

        // Hold cancellation uncommitted. Each API write must wait on the same row before checking state: a new wish in
        // the participant's signup editor, a new run, a new seat on the run, and a new seat in the participant's seat
        // editor.
        for (var operation = 0; operation < 4; operation++)
        {
            await Change(false);
            await using var cancelling = new FastasysDbContext(options);
            await using var transaction = await cancelling.Database.BeginTransactionAsync(Ct);
            var now = DateTimeOffset.UtcNow;
            await cancelling.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE schedule SET "CancelledAt" = {now} WHERE "Id" = {scheduleId}
                """,
                Ct
            );
            var signal = new LockAttempt();
            await using var allocating = new FastasysDbContext(
                new DbContextOptionsBuilder<FastasysDbContext>(options).AddInterceptors(signal).Options
            );
            async Task<IActionResult> Write()
            {
                if (operation == 0)
                    return await new ParticipantSignupsController(
                        allocating,
                        NullLogger<ParticipantSignupsController>.Instance, new ActivityWishTestServices(allocating)
                    ).Update(other.Id, new([new(scheduleId, RunSeatRole.Player, 1)]));
                if (operation == 3)
                    return (
                        await new ParticipantSeatsController(
                            allocating,
                            NullLogger<ParticipantSeatsController>.Instance, ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(allocating), new ActivityRunTestServices(allocating)
                        ).Update(other.Id, new([new(run.Id, RunSeatRole.Player)]))
                    ).Result!;
                var controller = new RunsController(
                    allocating,
                    NullLogger<RunsController>.Instance,
                    new KarmaService(allocating),
                    TestRoomFacts.Booking(allocating), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(allocating), new ActivityRunTestServices(allocating));
                return operation == 1
                    ? (await controller.Create(new(scheduleId, run.RoomId))).Result!
                    : (await controller.CreateSeat(run.Id, new(other.Id, RunSeatRole.Player))).Result!;
            }
            var write = Write();
            await signal.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.False(write.IsCompleted);
            await transaction.CommitAsync(Ct);
            var result = await write.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.IsType<ConflictObjectResult>(result);
            Assert.Equal(1, await db.ScheduleSignups.CountAsync(Ct));
            Assert.Equal(1, await db.Runs.CountAsync(Ct));
            Assert.Equal(1, await db.RunSeats.CountAsync(Ct));
        }

        // A concurrent room allocation must commit before restoration checks retained bookings.
        await using (var reserving = new FastasysDbContext(options))
        {
            var competing = new Schedule
            {
                Activity = new Activity { Title = "Room competitor" },
                StartTime = start,
                EndTime = end,
            };
            reserving.Add(competing);
            await reserving.SaveChangesAsync(Ct);
            await using var reservation = await reserving.Database.BeginTransactionAsync(Ct);
            await ScheduleWriteLock.AcquireRoomsAsync(reserving);
            var competingRun = new Run
            {
                ScheduleId = competing.Id,
                RoomId = roomId,
                Number = 1,
            };
            reserving.Add(competingRun);
            await reserving.SaveChangesAsync(Ct);
            var signal = new LockAttempt("\"Rooms\"");
            await using var restoring = new FastasysDbContext(
                new DbContextOptionsBuilder<FastasysDbContext>(options).AddInterceptors(signal).Options
            );
            var restore = new ActivitiesController(
                restoring,
                NullLogger<ActivitiesController>.Instance,
                new KarmaService(restoring),
                TestRoomFacts.Booking(restoring), ParticipantModuleTestServices.Resolve<IActivityScheduleReferences>(restoring), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(restoring), ActivityModuleTestServices.Catalog(restoring), ActivityModuleTestServices.Schedules(restoring)).SetCancellation(activityId, scheduleId, new(false));
            await signal.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.False(restore.IsCompleted);
            await reservation.CommitAsync(Ct);
            Assert.IsType<ConflictObjectResult>((await restore.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Result);
            reserving.Remove(competingRun);
            reserving.Remove(competing);
            await reserving.SaveChangesAsync(Ct);
        }

        // Rolling back the IsCancelled removal rebuilds the flag from CancelledAt, so the karma migration's rollback
        // still refuses; rolling forward again keeps the cancellation time
        var cancelledAt = (await db.Schedules.AsNoTracking().SingleAsync(Ct)).CancelledAt;
        Assert.NotNull(cancelledAt);
        // Roll back module-owned tables before intentionally reverting the legacy schema.
        await activitiesMigrator.MigrateAsync("0", Ct);
        await migrator.MigrateAsync(KarmaMigration, Ct);
        Assert.True(
            await db
                .Database.SqlQuery<bool>(
                    $"""
                    SELECT "IsCancelled" AS "Value" FROM schedule WHERE "Id" = {scheduleId}
                    """
                )
                .SingleAsync(Ct)
        );
        var refusal = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(PreviousMigration, Ct));
        Assert.Contains("cancelled occurrences", refusal.MessageText);
        await migrator.MigrateAsync(cancellationToken: Ct);
        await activitiesMigrator.MigrateAsync(cancellationToken: Ct);
        Assert.Equal(cancelledAt, (await db.Schedules.AsNoTracking().SingleAsync(Ct)).CancelledAt);
        await Change(false);
        await activitiesMigrator.MigrateAsync("0", Ct);
        await migrator.MigrateAsync(PreviousMigration, Ct);
        Assert.Equal(
            start,
            await db
                .Database.SqlQuery<DateTime>(
                    $"""
                    SELECT "StartTime" AS "Value" FROM schedule WHERE "Id" = {scheduleId}
                    """
                )
                .SingleAsync(Ct)
        );
        await migrator.MigrateAsync(cancellationToken: Ct);
        await activitiesMigrator.MigrateAsync(cancellationToken: Ct);
        Assert.Null((await db.Schedules.AsNoTracking().SingleAsync(Ct)).CancelledAt);
        Assert.Equal(1, await db.RunSeats.CountAsync(Ct));
    }

    private sealed class LockAttempt(string target = "schedule") : DbCommandInterceptor
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (
                command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal)
                && command.CommandText.Contains(target, StringComparison.Ordinal)
            )
                Started.TrySetResult(true);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
