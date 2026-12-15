using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Fastasys.Tests;

public class SignupMigrationPostgresTests
{
    private const string PreviousMigration = "20261204115334_AddFoodServings";
    private const string SignupMigration = "20261211165508_AddSignup";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task LegacyWearCatalogIsPreservedThroughUpgradeAndRollback()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, Ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "WearItems" ("Description", "Name", "Price", "Size", "Stock")
            VALUES ('Original description', 'Existing hoodie', 123.45, 'Special', 3)
            """,
            Ct
        );
        var original = await db.Database.SqlQueryRaw<string>(
            """SELECT to_jsonb(item)::text AS "Value" FROM "WearItems" item"""
        ).SingleAsync(Ct);

        await migrator.MigrateAsync(SignupMigration, Ct);
        var archived = await db.Database.SqlQueryRaw<string>(
            """SELECT to_jsonb(item)::text AS "Value" FROM legacy_signup_wear_items item"""
        ).SingleAsync(Ct);
        Assert.Equal(original, archived);

        await migrator.MigrateAsync(PreviousMigration, Ct);
        var restored = await db.Database.SqlQueryRaw<string>(
            """SELECT to_jsonb(item)::text AS "Value" FROM "WearItems" item"""
        ).SingleAsync(Ct);
        Assert.Equal(original, restored);
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "WearItems" ("Description", "Name", "Price", "Size", "Stock")
            VALUES ('Added after rollback', 'New hoodie', 50, '', 1)
            """,
            Ct
        );
    }

    [PostgresFact]
    public async Task UpgradeStillRefusesToDropUnmappedSignupData()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, Ct);
        await db.Database.ExecuteSqlRawAsync(
            """INSERT INTO "EntranceTypes" ("IsActive", "Name", "Price") VALUES (true, 'Existing ticket', 123)""",
            Ct
        );

        var error = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(SignupMigration, Ct));
        Assert.Equal("P0001", error.SqlState);
        var preserved = await db.Database.SqlQueryRaw<string>(
            """SELECT "Name" AS "Value" FROM "EntranceTypes" """
        ).SingleAsync(Ct);
        Assert.Equal("Existing ticket", preserved);
        Assert.Equal(PreviousMigration, (await db.Database.GetAppliedMigrationsAsync(Ct)).Last());
    }
}
