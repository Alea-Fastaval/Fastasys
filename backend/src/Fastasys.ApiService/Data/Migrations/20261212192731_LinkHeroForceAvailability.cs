using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinkHeroForceAvailability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AvailabilityCategoryId",
                table: "HeroForceCategories",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_HeroForceCategories_AvailabilityCategoryId",
                table: "HeroForceCategories",
                column: "AvailabilityCategoryId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_HeroForceCategories_hero_force_categories_AvailabilityCateg~",
                table: "HeroForceCategories",
                column: "AvailabilityCategoryId",
                principalTable: "hero_force_categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HeroForceCategories_hero_force_categories_AvailabilityCateg~",
                table: "HeroForceCategories");

            migrationBuilder.DropIndex(
                name: "IX_HeroForceCategories_AvailabilityCategoryId",
                table: "HeroForceCategories");

            migrationBuilder.DropColumn(
                name: "AvailabilityCategoryId",
                table: "HeroForceCategories");
        }
    }
}
