using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.HeroForce.Persistence;

internal sealed class HeroDbContext(DbContextOptions<HeroDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_HeroForce";
    internal DbSet<HeroTaskCategory> HeroTaskCategories => Set<HeroTaskCategory>();
    internal DbSet<ParticipantHeroAvailability> ParticipantHeroAvailability => Set<ParticipantHeroAvailability>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HeroParticipantReference>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<HeroTaskCategory>(category =>
        {
            category.Property(c => c.Id).HasIdentityOptions(startValue: HeroTaskCategory.FirstNewId);
            if (!Database.IsRelational())
                category.HasData(HeroCategorySeed.Categories.Select(row => new HeroTaskCategory { Id = row.Id, NameDanish = row.Danish, NameEnglish = row.English }));
        });
        modelBuilder.Entity<ParticipantHeroAvailability>(availability =>
        {
            availability.Property(a => a.Period).HasConversion<string>();
            availability
                .HasOne(a => a.Participant)
                .WithMany()
                .HasForeignKey(a => a.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            availability
                .HasOne(a => a.Category)
                .WithMany()
                .HasForeignKey(a => a.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            availability
                .HasIndex(a => new
                {
                    a.ParticipantId,
                    a.Date,
                    a.Period,
                    a.CategoryId,
                })
                .IsUnique()
                .AreNullsDistinct(false);
        });

    }
}
