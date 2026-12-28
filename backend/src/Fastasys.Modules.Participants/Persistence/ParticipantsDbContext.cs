using Fastasys.ApiService.Data.Seed;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Participants.Persistence;

internal sealed class ParticipantsDbContext(DbContextOptions<ParticipantsDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Participants";
    internal DbSet<IdCardTemplate> IdCardTemplates => Set<IdCardTemplate>();
    internal DbSet<IdCardTemplateItem> IdCardTemplateItems => Set<IdCardTemplateItem>();
    internal DbSet<ParticipantPhoto> ParticipantPhotos => Set<ParticipantPhoto>();
    internal DbSet<ParticipantCategory> ParticipantCategories => Set<ParticipantCategory>();
    internal DbSet<Country> Countries => Set<Country>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ParticipantReference>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<ParticipantCategory>()
            .HasOne(c => c.IdCardTemplate).WithMany().HasForeignKey(c => c.IdCardTemplateId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<IdCardTemplateItem>(item =>
        {
            item.HasOne(i => i.Template).WithMany(t => t.Items).HasForeignKey(i => i.TemplateId).OnDelete(DeleteBehavior.Cascade);
            item.Property(i => i.Type).HasConversion<string>();
            item.Property(i => i.DataSource).HasConversion<string>();
        });
        modelBuilder.Entity<ParticipantPhoto>().HasOne(p => p.Participant).WithOne()
            .HasForeignKey<ParticipantPhoto>(p => p.ParticipantId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ParticipantCategory>().HasData(ParticipantCategorySeed.Rows.Select(row =>
            new ParticipantCategory { Id = row.Id, Name = row.Name, IsOrganizer = row.IsOrganizer }));
        modelBuilder.Entity<Country>().HasData(CountrySeed.All.Select(row =>
            new Country { Code = row.Code, NameDanish = row.NameDanish, NameEnglish = row.NameEnglish }));
    }
}

internal sealed class ParticipantReference { public int Id { get; set; } }
