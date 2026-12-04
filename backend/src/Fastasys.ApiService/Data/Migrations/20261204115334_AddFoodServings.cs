using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFoodServings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Diet",
                table: "FoodTypes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MealPeriod",
                table: "FoodTypes",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FoodServings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    MealPeriod = table.Column<string>(type: "text", nullable: false),
                    StartsAt = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    EndsAt = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodServings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FoodHandouts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ServingId = table.Column<int>(type: "integer", nullable: false),
                    ParticipantId = table.Column<int>(type: "integer", nullable: false),
                    FoodTypeId = table.Column<int>(type: "integer", nullable: false),
                    OrderDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    HandedOutAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UndoneAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodHandouts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FoodHandouts_FoodServings_ServingId",
                        column: x => x.ServingId,
                        principalTable: "FoodServings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FoodHandouts_ParticipantFoods_ParticipantId_FoodTypeId_Orde~",
                        columns: x => new { x.ParticipantId, x.FoodTypeId, x.OrderDate },
                        principalTable: "ParticipantFoods",
                        principalColumns: new[] { "ParticipantId", "FoodTypeId", "Date" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FoodOffers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ServingId = table.Column<int>(type: "integer", nullable: false),
                    ParticipantId = table.Column<int>(type: "integer", nullable: false),
                    FoodTypeId = table.Column<int>(type: "integer", nullable: false),
                    OrderDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    OfferedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BuyerId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodOffers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FoodOffers_FoodServings_ServingId",
                        column: x => x.ServingId,
                        principalTable: "FoodServings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FoodOffers_ParticipantFoods_ParticipantId_FoodTypeId_OrderD~",
                        columns: x => new { x.ParticipantId, x.FoodTypeId, x.OrderDate },
                        principalTable: "ParticipantFoods",
                        principalColumns: new[] { "ParticipantId", "FoodTypeId", "Date" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FoodServingTypes",
                columns: table => new
                {
                    FoodServingId = table.Column<int>(type: "integer", nullable: false),
                    FoodTypesId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FoodServingTypes", x => new { x.FoodServingId, x.FoodTypesId });
                    table.ForeignKey(
                        name: "FK_FoodServingTypes_FoodServings_FoodServingId",
                        column: x => x.FoodServingId,
                        principalTable: "FoodServings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FoodServingTypes_FoodTypes_FoodTypesId",
                        column: x => x.FoodTypesId,
                        principalTable: "FoodTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FoodHandouts_ParticipantId_FoodTypeId_OrderDate",
                table: "FoodHandouts",
                columns: new[] { "ParticipantId", "FoodTypeId", "OrderDate" });

            migrationBuilder.CreateIndex(
                name: "IX_FoodHandouts_ServingId",
                table: "FoodHandouts",
                column: "ServingId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodOffers_ParticipantId_FoodTypeId_OrderDate",
                table: "FoodOffers",
                columns: new[] { "ParticipantId", "FoodTypeId", "OrderDate" });

            migrationBuilder.CreateIndex(
                name: "IX_FoodOffers_ServingId",
                table: "FoodOffers",
                column: "ServingId");

            migrationBuilder.CreateIndex(
                name: "IX_FoodServings_Date_MealPeriod",
                table: "FoodServings",
                columns: new[] { "Date", "MealPeriod" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FoodServingTypes_FoodTypesId",
                table: "FoodServingTypes",
                column: "FoodTypesId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FoodHandouts");

            migrationBuilder.DropTable(
                name: "FoodOffers");

            migrationBuilder.DropTable(
                name: "FoodServingTypes");

            migrationBuilder.DropTable(
                name: "FoodServings");

            migrationBuilder.DropColumn(
                name: "Diet",
                table: "FoodTypes");

            migrationBuilder.DropColumn(
                name: "MealPeriod",
                table: "FoodTypes");
        }
    }
}
