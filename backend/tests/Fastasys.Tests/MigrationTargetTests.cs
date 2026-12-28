using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class MigrationTargetTests
{
    [Fact]
    public void LatestLegacyMigrationTargetMatchesTheCurrentRelationalModel()
    {
        // Model metadata only: no connection is opened.
        using var db = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused").Options);
        var migrations = db.GetService<IMigrationsAssembly>();
        var latest = migrations.CreateMigration(migrations.Migrations.Last().Value, db.Database.ProviderName!);
        var target = db.GetService<IModelRuntimeInitializer>().Initialize(latest.TargetModel, designTime: true);
        Assert.False(db.GetService<IMigrationsModelDiffer>().HasDifferences(
            target.GetRelationalModel(), db.GetService<IDesignTimeModel>().Model.GetRelationalModel()));
    }
}
