using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Outlets.Persistence;

internal sealed class OutletsDbContext(DbContextOptions<OutletsDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Outlets";
    internal DbSet<SalesOutlet> SalesOutlets => Set<SalesOutlet>();
    internal DbSet<SalesOutletMember> SalesOutletMembers => Set<SalesOutletMember>();
    internal DbSet<Product> Products => Set<Product>();
    internal DbSet<Sale> Sales => Set<Sale>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutletUser>().ToTable("users", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<OutletParticipant>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<SalesOutlet>().HasIndex(outlet => outlet.NormalizedName).IsUnique();
        modelBuilder.Entity<SalesOutletMember>(member =>
        {
            member.HasKey(link => new { link.OutletId, link.UserId });
            member.HasOne(link => link.Outlet).WithMany(outlet => outlet.Members)
                .HasForeignKey(link => link.OutletId).OnDelete(DeleteBehavior.Restrict);
            member.HasOne(link => link.User).WithMany()
                .HasForeignKey(link => link.UserId).OnDelete(DeleteBehavior.Cascade);
            member.Property(link => link.Role).HasConversion<string>();
        });
        modelBuilder.Entity<Product>(product =>
        {
            product.HasOne(item => item.Outlet).WithMany()
                .HasForeignKey(item => item.OutletId).OnDelete(DeleteBehavior.Restrict);
            product.HasIndex(item => new { item.OutletId, item.Sku }).IsUnique();
        });
    }
}
