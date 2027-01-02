using Fastasys.Modules.Voting.Persistence;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public class ScenarioVotingMigrationPostgresTests
{
    [PostgresFact]
    public async Task UpgradeFromOrganizerDirectoryPreservesParticipantAndAddsVotingSchema()
    {
        const string organizerMigration = "20261212185758_AddOrganizerDirectory";
        const string votingMigration = "20261212190629_AddScenarioVoting";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();

        await migrator.MigrateAsync(organizerMigration, ct);
        var original = new Participant { FirstName = "Test organizer", OrganizerTitle = "Volunteer coordinator" };
        db.Participants.Add(original);
        await db.SaveChangesAsync(ct);

        await migrator.MigrateAsync(votingMigration, ct);

        var preserved = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == original.Id, ct);
        Assert.Equal(original.FirstName, preserved.FirstName);
        Assert.Equal(original.OrganizerTitle, preserved.OrganizerTitle);
        await using var votes = new VotingDbContext(database.VotingOptions);
        Assert.Empty(await votes.ScenarioBallots.ToListAsync(ct));
        Assert.Equal(
            1,
            await db
                .Database.SqlQueryRaw<int>(
                    """SELECT count(*)::int AS "Value" FROM privileges WHERE "Key" = 'scenario_vote_jury'"""
                )
                .SingleAsync(ct)
        );
        Assert.Contains(votingMigration, await db.Database.GetAppliedMigrationsAsync(ct));
    }
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveExistingVoteAndScheduleRestriction()
    {
        const string previous = "20261228142920_TransferOutletsOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var legacy = new FastasysDbContext(database.Options);
        await using var voting = new VotingDbContext(database.VotingOptions);
        var migrator = legacy.GetService<IMigrator>();
        await migrator.MigrateAsync(previous, ct);
        var now = new DateTimeOffset(2027, 3, 25, 16, 0, 0, TimeSpan.Zero);
        var schedule = new Schedule
        {
            ActivityId = await PostgresTestDatabase.InsertLegacyActivityAsync(legacy, "Preserved scenario", ct),
            StartTime = now.UtcDateTime.AddHours(-2),
            EndTime = now.UtcDateTime.AddHours(-1),
        };
        legacy.Schedules.Add(schedule);
        await legacy.SaveChangesAsync(ct);
        voting.ScenarioBallots.Add(new ScenarioBallot
        {
            CodeHash = new string('A', 64),
            ScheduleId = schedule.Id,
            ExpiresAt = now.AddDays(1),
            CastAt = now,
            Choice = false
        });
        await voting.SaveChangesAsync(ct);
        var table = await TableId();

        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => voting.Database.MigrateAsync(ct));
        await legacy.Database.MigrateAsync(ct);
        await voting.Database.MigrateAsync(ct);
        await AssertPreserved();
        await voting.GetService<IMigrator>().MigrateAsync("0", ct);
        await migrator.MigrateAsync(previous, ct);
        await AssertPreserved();
        await legacy.Database.MigrateAsync(ct);
        await voting.Database.MigrateAsync(ct);
        await AssertPreserved();

        legacy.Schedules.Remove(schedule);
        await Assert.ThrowsAsync<DbUpdateException>(() => legacy.SaveChangesAsync(ct));
        Assert.False((await voting.ScenarioBallots.AsNoTracking().SingleAsync(ct)).Choice);

        async Task<long> TableId() => await legacy.Database.SqlQueryRaw<long>(
            """SELECT 'scenario_ballots'::regclass::oid::bigint AS "Value" """).SingleAsync(ct);

        async Task AssertPreserved()
        {
            Assert.Equal(table, await TableId());
            var retained = await voting.ScenarioBallots.AsNoTracking().SingleAsync(ct);
            Assert.Equal(schedule.Id, retained.ScheduleId);
            Assert.Equal(now, retained.CastAt);
            Assert.False(retained.Choice);
        }
    }

}
