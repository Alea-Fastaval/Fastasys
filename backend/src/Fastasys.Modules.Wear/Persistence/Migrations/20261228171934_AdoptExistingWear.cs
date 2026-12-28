using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Wear.Persistence.Migrations
{
    public partial class AdoptExistingWear : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $wear$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228171928_TransferWearOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Wear.';
                    END IF;
                    PERFORM "Id", "Kind", "NameDanish", "NameEnglish", "Position" FROM wear_attributes LIMIT 0;
                    PERFORM "Id", "FileName", "ContentType", "Data" FROM wear_images LIMIT 0;
                    PERFORM "Id", "NameDanish", "NameEnglish", "DescriptionDanish", "DescriptionEnglish", "Position", "MaxOrder", "IsRequired" FROM wear_types LIMIT 0;
                    PERFORM "Id", "WearImageId", "WearTypeId", "AttributeId" FROM wear_image_links LIMIT 0;
                    PERFORM "Id", "WearTypeId", "ParticipantCategoryId", "Price" FROM wear_prices LIMIT 0;
                    PERFORM "WearTypeId", "Variant", "AttributeId" FROM wear_variant_attributes LIMIT 0;
                    PERFORM "Id", "ParticipantId", "WearPriceId", "Amount", "IsReceived" FROM participant_wear_orders LIMIT 0;
                    PERFORM "OrderId", "AttributeId" FROM participant_wear_order_attributes LIMIT 0;
                END;
                $wear$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
