using Fastasys.Modules.Payments.Persistence;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Modules.Signup.Persistence;
using Fastasys.Modules.Tickets.Persistence;
using Fastasys.Modules.Participants.Persistence;
using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Reflection;

namespace Fastasys.Tests;

public sealed class MigrationTargetTests
{
    [Fact]
    public void LatestLegacyMigrationTargetMatchesTheCurrentRelationalModel()
    {
        // Model metadata only: no connection is opened.
        using var db = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused").Options);
        AssertTarget(db);
    }

    [Fact]
    public void LatestLegacyMigrationHasSingleContextMetadataAndNoPendingChanges()
    {
        using var db = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused").Options);
        var latest = db.GetService<IMigrationsAssembly>().Migrations.Last().Value;
        Assert.Equal(typeof(FastasysDbContext), Assert.Single(latest.GetCustomAttributes<DbContextAttribute>(inherit: true)).ContextType);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void LatestTicketMigrationTargetMatchesTheCurrentRelationalModel()
    {
        using var db = new TicketsDbContext(new DbContextOptionsBuilder<TicketsDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused").Options);
        AssertTarget(db);
    }

    [Fact]
    public void LatestParticipantMigrationTargetMatchesTheCurrentRelationalModel()
    {
        using var db = new ParticipantsDbContext(new DbContextOptionsBuilder<ParticipantsDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused").Options);
        AssertTarget(db);
    }

    [Fact]
    public void LatestSignupMigrationTargetMatchesTheCurrentRelationalModel()
    {
        using var db = new SignupDbContext(new DbContextOptionsBuilder<SignupDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused").Options);
        AssertTarget(db);
    }

    [Fact]
    public void LatestPaymentsMigrationTargetMatchesTheCurrentRelationalModel()
    {
        using var db = new PaymentsDbContext(new DbContextOptionsBuilder<PaymentsDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused").Options);
        AssertTarget(db);
    }

    [Fact]
    public void LatestActivitiesMigrationTargetMatchesTheCurrentRelationalModel()
    {
        using var db = new ActivitiesDbContext(new DbContextOptionsBuilder<ActivitiesDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only;Username=unused").Options);
        AssertTarget(db);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    private static void AssertTarget(DbContext db)
    {
        var migrations = db.GetService<IMigrationsAssembly>();
        var latest = migrations.CreateMigration(migrations.Migrations.Last().Value, db.Database.ProviderName!);
        var target = db.GetService<IModelRuntimeInitializer>().Initialize(latest.TargetModel, designTime: true);
        Assert.False(db.GetService<IMigrationsModelDiffer>().HasDifferences(
            target.GetRelationalModel(), db.GetService<IDesignTimeModel>().Model.GetRelationalModel()));
    }
}
