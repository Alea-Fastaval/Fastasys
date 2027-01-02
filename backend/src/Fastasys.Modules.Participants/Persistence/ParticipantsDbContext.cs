using Fastasys.ApiService.Data;
using Fastasys.Persistence;
using AuditEntry = Fastasys.ApiService.Data.Entities.AuditEntry;
using Fastasys.ApiService.Data.Seed;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Participants.Persistence;

internal sealed class ParticipantsDbContext(DbContextOptions<ParticipantsDbContext> options, IAuditRequest? auditRequest = null) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Participants";
    internal DbSet<Participant> Participants => Set<Participant>();
    internal DbSet<ParticipantCodeRecovery> CodeRecoveries => Set<ParticipantCodeRecovery>();
    internal DbSet<ParticipantSignupAccess> SignupAccessLinks => Set<ParticipantSignupAccess>();
    internal DbSet<IdCardTemplate> IdCardTemplates => Set<IdCardTemplate>();
    internal DbSet<IdCardTemplateItem> IdCardTemplateItems => Set<IdCardTemplateItem>();
    internal DbSet<ParticipantPhoto> ParticipantPhotos => Set<ParticipantPhoto>();
    internal DbSet<ParticipantCategory> ParticipantCategories => Set<ParticipantCategory>();
    internal DbSet<Country> Countries => Set<Country>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditEntry>().ToTable("audit_entries", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<AuditEntry>().HasIndex(entry => new { entry.OccurredAtUtc, entry.Id });
        modelBuilder.Entity<ParticipantAreaReference>().ToTable("organizer_areas", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<ParticipantActivityReference>().ToTable("activities", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<Participant>(participant =>
        {
            participant.ToTable("participants");
            // Both the legacy check-in and audited bank records update the same whole-DKK balance.
            participant.Property(p => p.AmountPaid).IsConcurrencyToken();
            // A fully prepaid participant may check in without changing AmountPaid. Only one
            // concurrent transition may succeed, and an old undo must not erase a newer check-in.
            participant.Property(p => p.CheckedInAt).IsConcurrencyToken();
            participant.Property(p => p.PreferredLanguage).HasConversion<string>();
            participant.PrimitiveCollection(p => p.ActivityLanguages).ElementType().HasConversion<string>();
            participant.PrimitiveCollection(p => p.SleepingAreas).ElementType().HasConversion<string>();
            participant.HasOne(p => p.Category)
                .WithMany()
                .HasForeignKey(p => p.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            participant.HasOne(p => p.Country)
                .WithMany()
                .HasForeignKey(p => p.CountryCode)
                .OnDelete(DeleteBehavior.Restrict);
            participant.HasOne(p => p.OrganizerArea)
                .WithMany()
                .HasForeignKey(p => p.OrganizerAreaId)
                .OnDelete(DeleteBehavior.Restrict);
            participant.HasOne(p => p.ReportsToOrganizer)
                .WithMany()
                .HasForeignKey(p => p.ReportsToOrganizerId)
                .OnDelete(DeleteBehavior.SetNull);
            participant.HasOne(p => p.GameActivity)
                .WithMany()
                .HasForeignKey(p => p.GameActivityId)
                .OnDelete(DeleteBehavior.Restrict);

            // The previous system participantidtemplates cascades on template delete: the participant gets the category's template
            participant.HasOne(p => p.IdCardTemplate)
                .WithMany()
                .HasForeignKey(p => p.IdCardTemplateId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ParticipantSignupAccess>(access =>
        {
            access.ToTable("participant_signup_access_links");
            access.HasKey(row => row.ParticipantId);
            access.Property(row => row.ParticipantId).ValueGeneratedNever();
            access.Property(row => row.ReleaseVersion).HasMaxLength(64);
            access.Property(row => row.TokenHash).HasMaxLength(64);
            access.Property(row => row.CredentialVersion).HasMaxLength(64);
            access.HasIndex(row => row.TokenHash).IsUnique();
            access.HasIndex(row => row.ExpiresAt);
            access.HasOne<Participant>().WithOne().HasForeignKey<ParticipantSignupAccess>(row => row.ParticipantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ParticipantCodeRecovery>(recovery =>
        {
            recovery.ToTable("participant_code_recoveries");
            recovery.HasKey(row => row.ParticipantId);
            recovery.Property(row => row.ParticipantId).ValueGeneratedNever();
            recovery.Property(row => row.ReleaseVersion).HasMaxLength(64);
            recovery.Property(row => row.TokenHash).HasMaxLength(64);
            recovery.Property(row => row.CredentialVersion).HasMaxLength(64);
            recovery.HasIndex(row => row.TokenHash).IsUnique();
            recovery.HasIndex(row => row.ExpiresAt);
            recovery.HasOne<Participant>().WithOne().HasForeignKey<ParticipantCodeRecovery>(row => row.ParticipantId).OnDelete(DeleteBehavior.Cascade);
        });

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
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (auditRequest?.Actor is not int actor) return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        var changes = ParticipantAudit.Capture(ChangeTracker);
        return changes.Length == 0 ? base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)
            : AuditedSave.ExecuteAsync(this, base.SaveChangesAsync, acceptAllChangesOnSuccess, actor, changes, cancellationToken);
    }
}
