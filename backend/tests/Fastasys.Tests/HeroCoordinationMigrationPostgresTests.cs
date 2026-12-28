using Fastasys.Modules.Voting.Persistence;
using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public class HeroCoordinationMigrationPostgresTests
{
    [PostgresFact]
    public async Task UpgradeAfterScenarioVotingKeepsExistingHeroForceCategoryUnlinked()
    {
        const string votingMigration = "20261212190629_AddScenarioVoting";
        const string heroMigration = "20261212192731_LinkHeroForceAvailability";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(votingMigration, ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "HeroForceCategories" ("Name", "Description", "ColorHex")
            VALUES ('Existing category', 'Preserve this category', '#112233')
            """,
            ct
        );

        await migrator.MigrateAsync(heroMigration, ct);

        var preserved = await db
            .Database.SqlQueryRaw<string>(
                """
                SELECT "Description" AS "Value" FROM "HeroForceCategories"
                WHERE "Name" = 'Existing category' AND "AvailabilityCategoryId" IS NULL
                """
            )
            .SingleAsync(ct);
        Assert.Equal("Preserve this category", preserved);
        await using var votes = new VotingDbContext(database.VotingOptions);
        Assert.Empty(await votes.ScenarioBallots.ToListAsync(ct));
        Assert.Contains(heroMigration, await db.Database.GetAppliedMigrationsAsync(ct));
    }
}
