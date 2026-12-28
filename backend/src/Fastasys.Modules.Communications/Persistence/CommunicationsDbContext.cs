using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Communications.Persistence;

internal sealed class CommunicationsDbContext(DbContextOptions<CommunicationsDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Communications";
    internal DbSet<EmailTemplateOverride> EmailTemplateOverrides => Set<EmailTemplateOverride>();
    internal DbSet<Newsletter> Newsletters => Set<Newsletter>();
    internal DbSet<Ticket> Tickets => Set<Ticket>();
    internal DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();
    internal DbSet<SmsLog> SmsLogs => Set<SmsLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Newsletter>().ToTable("Newsletters");
        modelBuilder.Entity<Ticket>().ToTable("Tickets");
        modelBuilder.Entity<TicketMessage>().ToTable("TicketMessages");
        // Account deletion must never cascade into existing support conversations.
        modelBuilder.Entity<Ticket>().HasOne(t => t.CreatedBy).WithMany().HasForeignKey(t => t.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TicketMessage>().HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<SmsLog>().ToTable("SmsLogs");
        modelBuilder.Entity<SupportUser>().ToTable("users", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<EmailTemplateOverride>(template =>
        {
            template.ToTable("email_template_overrides");
            template.HasKey(t => new { t.Key, t.Language });
            template.Property(t => t.Key).HasMaxLength(100);
            template.Property(t => t.Language).HasMaxLength(2);
            template.Property(t => t.Subject).HasMaxLength(200);
            template.Property(t => t.Body).HasMaxLength(20000);
            template.Property(t => t.Revision).IsConcurrencyToken();
        });
    }
}
