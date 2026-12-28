using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Boardgames.Persistence;

internal sealed class BoardgamesDbContext(DbContextOptions<BoardgamesDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Boardgames";
    internal DbSet<Boardgame> Boardgames => Set<Boardgame>();
    internal DbSet<BoardgameLoan> BoardgameLoans => Set<BoardgameLoan>();
    internal DbSet<LoanItem> LoanItems => Set<LoanItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Boardgame>().ToTable("Boardgames");
        modelBuilder.Entity<BoardgameLoan>().ToTable("BoardgameLoans");
        modelBuilder.Entity<LoanItem>().ToTable("LoanItems");
        modelBuilder.Entity<BorrowerIdentity>(entity =>
        {
            entity.ToTable("participants", table => table.ExcludeFromMigrations());
            entity.Property(row => row.FirstName).HasMaxLength(128);
            entity.Property(row => row.LastName).HasMaxLength(256);
            entity.Property(row => row.Nickname).HasMaxLength(256);
        });
    }

    internal static void ConfigurePostgres(DbContextOptionsBuilder options, string connectionString) =>
        ModuleDbContexts.ConfigurePostgres(options, connectionString, HistoryTable);
}
