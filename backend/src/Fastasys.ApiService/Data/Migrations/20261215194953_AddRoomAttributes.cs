using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRoomAttributes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowsSleeping",
                table: "Rooms",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SleepingCapacity",
                table: "Rooms",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RoomAttributeDefinitions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NameKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Type = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    OptionsJson = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomAttributeDefinitions", x => x.Id);
                    table.CheckConstraint("CK_RoomAttributeDefinitions_Type", " \"Type\" IN ('boolean', 'integer', 'text', 'longText', 'dropdown') ");
                });

            migrationBuilder.CreateTable(
                name: "RoomAttributeValues",
                columns: table => new
                {
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    DefinitionId = table.Column<int>(type: "integer", nullable: false),
                    BooleanValue = table.Column<bool>(type: "boolean", nullable: true),
                    IntegerValue = table.Column<int>(type: "integer", nullable: true),
                    TextValue = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomAttributeValues", x => new { x.RoomId, x.DefinitionId });
                    table.CheckConstraint("CK_RoomAttributeValues_OneValue", "num_nonnulls(\"BooleanValue\", \"IntegerValue\", \"TextValue\") = 1 AND (\"IntegerValue\" IS NULL OR \"IntegerValue\" >= 0)");
                    table.ForeignKey(
                        name: "FK_RoomAttributeValues_RoomAttributeDefinitions_DefinitionId",
                        column: x => x.DefinitionId,
                        principalTable: "RoomAttributeDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RoomAttributeValues_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Rooms_SleepingCapacity",
                table: "Rooms",
                sql: "(\"AllowsSleeping\" AND \"SleepingCapacity\" IS NOT NULL AND \"SleepingCapacity\" >= 0) OR (NOT \"AllowsSleeping\" AND \"SleepingCapacity\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_RoomAttributeDefinitions_NameKey",
                table: "RoomAttributeDefinitions",
                column: "NameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RoomAttributeValues_DefinitionId",
                table: "RoomAttributeValues",
                column: "DefinitionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RoomAttributeValues");

            migrationBuilder.DropTable(
                name: "RoomAttributeDefinitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Rooms_SleepingCapacity",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "AllowsSleeping",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "SleepingCapacity",
                table: "Rooms");
        }
    }
}
