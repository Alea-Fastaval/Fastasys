using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Food.Persistence.Migrations
{
    public partial class AdoptExistingFood : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $food$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228172400_TransferFoodOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Food.';
                    END IF;
                    PERFORM "Id", "Name", "NameEnglish", "Price", "IsActive", "MealPeriod", "Diet" FROM "FoodTypes" LIMIT 0;
                    PERFORM "Id", "Date", "MealPeriod", "StartsAt", "EndsAt" FROM "FoodServings" LIMIT 0;
                    PERFORM "FoodServingId", "FoodTypesId" FROM "FoodServingTypes" LIMIT 0;
                    PERFORM "ParticipantId", "FoodTypeId", "Date", "Quantity" FROM "ParticipantFoods" LIMIT 0;
                    PERFORM "Id", "ServingId", "ParticipantId", "FoodTypeId", "OrderDate", "HandedOutAt", "UndoneAt" FROM "FoodHandouts" LIMIT 0;
                    PERFORM "Id", "ServingId", "ParticipantId", "FoodTypeId", "OrderDate", "OfferedAt", "ClosedAt", "BuyerId" FROM "FoodOffers" LIMIT 0;
                END;
                $food$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
