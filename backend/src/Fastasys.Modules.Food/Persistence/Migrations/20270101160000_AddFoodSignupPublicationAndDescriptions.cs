using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Food.Persistence.Migrations
{
    public partial class AddFoodSignupPublicationAndDescriptions : AdoptExistingFood
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DescriptionDanish",
                table: "FoodTypes",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "DescriptionEnglish",
                table: "FoodTypes",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "IsOfferedInSignup",
                table: "FoodTypes",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "DescriptionDanish", table: "FoodTypes");
            migrationBuilder.DropColumn(name: "DescriptionEnglish", table: "FoodTypes");
            migrationBuilder.DropColumn(name: "IsOfferedInSignup", table: "FoodTypes");
        }
    }
}
