using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.HeroForce.Persistence;

internal sealed class HeroDbContext(DbContextOptions<HeroDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_HeroForce";
    internal DbSet<HeroTaskCategory> HeroTaskCategories => Set<HeroTaskCategory>();
    internal DbSet<ParticipantHeroAvailability> ParticipantHeroAvailability => Set<ParticipantHeroAvailability>();

    internal DbSet<HeroForceCategory> HeroForceCategories => Set<HeroForceCategory>();
    internal DbSet<HeroForceShift> HeroForceShifts => Set<HeroForceShift>();
    internal DbSet<HeroStaffingRequest> HeroStaffingRequests => Set<HeroStaffingRequest>();
    internal DbSet<HeroForceShiftParticipant> HeroForceShiftParticipants => Set<HeroForceShiftParticipant>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HeroOrganizerAreaReference>().ToTable("organizer_areas", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<HeroStaffingRequest>(staffing =>
        {
            staffing.HasOne<HeroOrganizerAreaReference>().WithMany().HasForeignKey(row => row.OrganizerAreaId).OnDelete(DeleteBehavior.Restrict);
            staffing.Property(row => row.Revision).IsConcurrencyToken();
            staffing.Property(row => row.Title).HasMaxLength(120);
            staffing.Property(row => row.Description).HasMaxLength(500);
            staffing.Property(row => row.MeetingPlace).HasMaxLength(120);
        });
        modelBuilder.Entity<HeroForceShift>(shift =>
        {
            shift.HasOne(row => row.StaffingRequest).WithMany().HasForeignKey(row => row.StaffingRequestId).OnDelete(DeleteBehavior.Restrict);
            shift.Property(row => row.MeetingPlace).HasMaxLength(120);
        });
        modelBuilder.Entity<HeroForceShiftParticipant>().HasKey(gsp => new { gsp.ShiftId, gsp.ParticipantId });

        modelBuilder.Entity<HeroForceCategory>(category =>
        {
            category.HasIndex(c => c.AvailabilityCategoryId).IsUnique();
            category.HasOne(c => c.AvailabilityCategory)
                .WithMany()
                .HasForeignKey(c => c.AvailabilityCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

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
