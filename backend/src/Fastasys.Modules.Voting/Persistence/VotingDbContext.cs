using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Voting.Persistence;

internal sealed class VotingDbContext(DbContextOptions<VotingDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Voting";
    internal DbSet<ScenarioBallot> ScenarioBallots => Set<ScenarioBallot>();
    internal DbSet<VotingSchedule> Schedules => Set<VotingSchedule>();
    internal DbSet<VotingActivity> Activities => Set<VotingActivity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VotingActivity>().ToTable("activities", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<VotingSchedule>().ToTable("schedule", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<VotingScheduleBlock>().ToTable("schedule_blocks", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<ScenarioBallot>(ballot =>
        {
            ballot.HasKey(b => b.CodeHash);
            ballot.HasOne(b => b.Schedule)
                .WithMany()
                .HasForeignKey(b => b.ScheduleId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
