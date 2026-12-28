using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Signup.Persistence;

internal sealed class SignupDbContext(DbContextOptions<SignupDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Signup";
    internal DbSet<SignupSettings> SignupSettings => Set<SignupSettings>();
    internal DbSet<SignupFormPage> SignupFormPages => Set<SignupFormPage>();
    internal DbSet<SignupConfigModule> SignupConfigModules => Set<SignupConfigModule>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SignupSettings>(settings =>
        {
            settings.Property(s => s.Id).ValueGeneratedNever();
            settings.Property(s => s.IsOpen).IsConcurrencyToken();
            settings.Property(s => s.DatesRevision).IsConcurrencyToken();
            settings.Property(s => s.SignupStartLocal).HasColumnType("timestamp without time zone");
            settings.Property(s => s.JuniorSignupStart).HasColumnType("timestamp without time zone");
            settings.HasData(new SignupSettings());
        });
    }
}
