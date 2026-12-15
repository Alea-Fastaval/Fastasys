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
        Assert.Empty(await db.ScenarioBallots.ToListAsync(ct));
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
}
