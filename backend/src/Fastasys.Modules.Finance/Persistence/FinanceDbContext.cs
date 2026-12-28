using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Finance.Persistence;

internal sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Finance";
    internal DbSet<FestivalBudget> FestivalBudgets => Set<FestivalBudget>();
    internal DbSet<FestivalReceipt> FestivalReceipts => Set<FestivalReceipt>();
    internal DbSet<FestivalReceiptAllocation> FestivalReceiptAllocations => Set<FestivalReceiptAllocation>();
    internal DbSet<FestivalReceiptAttachment> FestivalReceiptAttachments => Set<FestivalReceiptAttachment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FinanceAreaReference>().ToTable("organizer_areas", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<FestivalBudget>(budget =>
        {
            budget.HasKey(row => new { row.Year, row.ScopeId });
            budget.Property(row => row.Stamp).IsConcurrencyToken();
            budget.HasOne<FinanceAreaReference>().WithMany().HasForeignKey(row => row.AreaId).OnDelete(DeleteBehavior.Restrict);
            budget.Property(row => row.Stage).HasMaxLength(16);
            budget.ToTable(table => table.HasCheckConstraint("CK_festival_budgets_scope",
                """("ScopeId" = 0 AND "AreaId" IS NULL) OR ("ScopeId" > 0 AND "AreaId" IS NOT NULL AND "ScopeId" = "AreaId")"""));
        });
        modelBuilder.Entity<FestivalBudgetRevision>(revision =>
        {
            revision.HasKey(row => new { row.Year, row.ScopeId, row.Number });
            revision.HasOne<FestivalBudget>().WithMany(row => row.Revisions)
                .HasForeignKey(row => new { row.Year, row.ScopeId }).OnDelete(DeleteBehavior.Restrict);
            revision.Property(row => row.Action).HasMaxLength(20);
            revision.Property(row => row.Note).HasMaxLength(1000);
        });
        modelBuilder.Entity<FestivalReceipt>(receipt =>
        {
            receipt.HasIndex(row => new { row.Year, row.Date });
            receipt.Property(row => row.Stamp).IsConcurrencyToken();
            receipt.Property(row => row.Description).HasMaxLength(200);
            receipt.Property(row => row.Purchaser).HasMaxLength(150);
            receipt.Property(row => row.Note).HasMaxLength(1000);
            receipt.Property(row => row.VoidReason).HasMaxLength(1000);
            receipt.Property(row => row.Amount).HasPrecision(12, 2);
        });
        modelBuilder.Entity<FestivalReceiptAllocation>(allocation =>
        {
            allocation.HasKey(row => new { row.ReceiptId, row.ScopeId, row.BudgetLineId });
            allocation.HasOne(row => row.Receipt).WithMany(row => row.Allocations)
                .HasForeignKey(row => row.ReceiptId).OnDelete(DeleteBehavior.Restrict);
            allocation.Property(row => row.Post).HasMaxLength(120);
            allocation.Property(row => row.LineTitle).HasMaxLength(160);
            allocation.Property(row => row.Amount).HasPrecision(12, 2);
        });
        modelBuilder.Entity<FestivalReceiptAttachment>(attachment =>
        {
            attachment.HasKey(row => row.ReceiptId);
            attachment.HasOne<FestivalReceipt>().WithOne().HasForeignKey<FestivalReceiptAttachment>(row => row.ReceiptId)
                .OnDelete(DeleteBehavior.Restrict);
            attachment.Property(row => row.Extension).HasMaxLength(5);
        });
    }
}

// Existing organizer-area principal; Finance owns neither writes nor migrations for it.
internal sealed class FinanceAreaReference
{
    public int Id { get; set; }
}
