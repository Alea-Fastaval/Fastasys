using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Tickets.Persistence;

internal sealed class TicketsDbContext(DbContextOptions<TicketsDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Tickets";
    internal DbSet<TicketType> TicketTypes => Set<TicketType>();
    internal DbSet<TicketCategory> TicketCategories => Set<TicketCategory>();
    internal DbSet<TicketSaleReference> ParticipantTickets => Set<TicketSaleReference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TicketType>(type =>
        {
            type.Property(t => t.Kind).HasConversion<string>();
            type.HasOne(t => t.TicketCategory)
                .WithMany()
                .HasForeignKey(t => t.TicketCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            type.Property(t => t.AgeGroup).HasConversion<string>().HasDefaultValue(TicketAgeGroup.All);
            // Existing types stay in the signup until someone unticks them. The sentinel makes EF send false: with the
            // CLR default (false) as sentinel, EF would leave false out of the insert and the database would store true.
            type.Property(t => t.IsOfferedInSignup).HasDefaultValue(true).HasSentinel(true);
        });

        modelBuilder.Entity<TicketParticipantReference>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<TicketSaleReference>(sale =>
        {
            sale.ToTable("participant_tickets");
            sale.HasKey(row => new { row.ParticipantId, row.TicketTypeId });
            sale.HasOne(row => row.Participant).WithMany().HasForeignKey(row => row.ParticipantId).OnDelete(DeleteBehavior.Cascade);
            sale.HasOne<TicketType>().WithMany().HasForeignKey(row => row.TicketTypeId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

// Module-owned participant entitlement; the participant principal is an excluded read-only reference.
internal sealed class TicketSaleReference
{
    public int ParticipantId { get; set; }
    public int TicketTypeId { get; set; }
    public TicketParticipantReference Participant { get; set; } = null!;
}

internal sealed class TicketParticipantReference
{
    public int Id { get; set; }
    public bool IsAnnulled { get; set; }
}
