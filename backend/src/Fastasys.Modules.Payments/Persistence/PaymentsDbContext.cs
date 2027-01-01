using Fastasys.ApiService.Data;
using Fastasys.Persistence;
using AuditEntry = Fastasys.ApiService.Data.Entities.AuditEntry;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Payments.Persistence;

internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options, IAuditRequest? auditRequest = null) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Payments";
    internal DbSet<Payment> Payments => Set<Payment>();
    internal DbSet<ParticipantCheckoutJobRow> CheckoutJobs => Set<ParticipantCheckoutJobRow>();
    internal DbSet<ParticipantBankPayment> BankPayments => Set<ParticipantBankPayment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditEntry>().ToTable("audit_entries", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<AuditEntry>().HasIndex(entry => new { entry.OccurredAtUtc, entry.Id });
        modelBuilder.Entity<PaymentParticipantReference>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<CheckoutSubmissionReference>().ToTable("signup_submissions", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<ParticipantCheckoutJobRow>(job =>
        {
            job.ToTable("payment_checkout_jobs");
            job.HasKey(j => j.SubmissionId);
            job.Property(j => j.SubmissionId).ValueGeneratedNever();
            job.HasOne<CheckoutSubmissionReference>().WithMany().HasForeignKey(j => j.SubmissionId).OnDelete(DeleteBehavior.Cascade);
            job.HasOne<PaymentParticipantReference>().WithMany().HasForeignKey(j => j.ParticipantId).OnDelete(DeleteBehavior.Cascade);
            job.HasIndex(j => new { j.State, j.LeaseUntil, j.CreatedAt });
            job.Property(j => j.TransactionId).HasMaxLength(128);
            job.Property(j => j.Reason).HasMaxLength(100);
        });
        modelBuilder.Entity<Payment>(payment =>
        {
            payment.ToTable("Payments");
            payment.HasOne(row => row.Participant).WithMany().HasForeignKey(row => row.ParticipantId).OnDelete(DeleteBehavior.Cascade);
            payment.Property(row => row.ProviderAccountReference).HasMaxLength(128);
            payment.Property(row => row.ProviderMemberId).HasMaxLength(128);
            payment.Property(row => row.ProviderInvoiceId).HasMaxLength(128);
            // Preserve the unconditional FK index for historical payments as well as the partial pilot index.
            payment.HasIndex(row => row.ParticipantId);
            // Hosted attempts are exclusive across provider and account. Legacy non-hosted
            // pending rows are handled conservatively by the coordinator, not reclassified.
            payment.HasIndex(row => row.ParticipantId, "IX_Payments_ParticipantId_ActiveHosted").IsUnique()
                .HasFilter("\"Status\" = 0 AND (\"ProviderAccountReference\" IS NOT NULL OR \"PaymentProvider\" IN ('ForeningLet', 'GoMember'))");
            payment.Property(row => row.CheckoutStage).IsConcurrencyToken();
            payment.Property(row => row.ReconciliationReviewReason).HasMaxLength(100);
            payment.Property(row => row.ReceiptMailReason).HasMaxLength(100);
            payment.HasIndex(row => new { row.ReceiptMailState, row.ReceiptMailUpdatedAt })
                .HasFilter("\"ReceiptMailState\" IS NOT NULL");
            payment.Property(row => row.ManualClosureReason).HasMaxLength(500);
            payment.HasIndex(row => new { row.Status, row.ReconcileAfter });
            payment.Property(row => row.ProtectedCheckoutUrl).HasMaxLength(4096);
            payment.HasIndex(row => new { row.PaymentProvider, row.ProviderAccountReference, row.ProviderInvoiceId }).IsUnique()
                .HasFilter("\"ProviderInvoiceId\" IS NOT NULL").HasDatabaseName("IX_Payments_ProviderAccountInvoice");
            payment.HasIndex(row => row.TransactionId).IsUnique().HasFilter("\"PaymentProvider\" = 'ForeningLet'");
        });
        modelBuilder.Entity<ParticipantBankPayment>(payment =>
        {
            payment.HasOne<PaymentParticipantReference>().WithMany().HasForeignKey(row => row.ParticipantId).OnDelete(DeleteBehavior.Restrict);
            payment.HasIndex(row => new { row.FestivalYear, row.NormalizedReference }).IsUnique().HasFilter("\"ReversedAt\" IS NULL");
            payment.Property(row => row.ReversedAt).IsConcurrencyToken();
            payment.Property(row => row.BankReference).HasMaxLength(120);
            payment.Property(row => row.NormalizedReference).HasMaxLength(120);
            payment.Property(row => row.BankFee).HasPrecision(12, 2);
            payment.Property(row => row.Note).HasMaxLength(1000);
            payment.Property(row => row.ReversalReason).HasMaxLength(1000);
        });


    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (auditRequest?.Actor is not int actor) return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        var changes = PaymentAudit.Capture(ChangeTracker);
        return changes.Length == 0 ? base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)
            : AuditedSave.ExecuteAsync(this, base.SaveChangesAsync, acceptAllChangesOnSuccess, actor, changes, cancellationToken);
    }
}
