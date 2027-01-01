using Fastasys.ApiService.Modules.Food.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Food.Persistence;

internal sealed class FoodDbContext(DbContextOptions<FoodDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Food";
    internal DbSet<FoodType> FoodTypes => Set<FoodType>();
    internal DbSet<ParticipantFood> ParticipantFoods => Set<ParticipantFood>();
    internal DbSet<FoodServing> FoodServings => Set<FoodServing>();
    internal DbSet<FoodHandout> FoodHandouts => Set<FoodHandout>();
    internal DbSet<FoodOffer> FoodOffers => Set<FoodOffer>();
    internal DbSet<FoodParticipant> Participants => Set<FoodParticipant>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FoodParticipant>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder
            .Entity<ParticipantFood>()
            .HasKey(pf => new
            {
                pf.ParticipantId,
                pf.FoodTypeId,
                pf.Date,
            });

        modelBuilder.Entity<FoodType>().Property(food => food.DescriptionDanish).HasMaxLength(2000).HasDefaultValue("");
        modelBuilder.Entity<FoodType>().Property(food => food.DescriptionEnglish).HasMaxLength(2000).HasDefaultValue("");
        modelBuilder.Entity<FoodType>().Property(food => food.IsOfferedInSignup).HasDefaultValue(true);
        modelBuilder.Entity<FoodType>().Property(food => food.MealPeriod).HasConversion<string>();
        modelBuilder.Entity<FoodType>().Property(food => food.Diet).HasConversion<string>();
        modelBuilder.Entity<FoodServing>().Property(serving => serving.MealPeriod).HasConversion<string>();
        modelBuilder.Entity<FoodServing>().HasIndex(serving => new { serving.Date, serving.MealPeriod }).IsUnique();
        modelBuilder.Entity<FoodServing>().HasMany(serving => serving.FoodTypes).WithMany().UsingEntity("FoodServingTypes");
        modelBuilder.Entity<FoodHandout>().HasOne(handout => handout.Order).WithMany(order => order.Handouts)
            .HasForeignKey(handout => new { handout.ParticipantId, handout.FoodTypeId, handout.OrderDate });
        modelBuilder.Entity<FoodOffer>().HasOne(offer => offer.Order).WithMany(order => order.Offers)
            .HasForeignKey(offer => new { offer.ParticipantId, offer.FoodTypeId, offer.OrderDate });

    }
}
