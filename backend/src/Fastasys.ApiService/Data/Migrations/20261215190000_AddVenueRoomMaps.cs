using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVenueRoomMaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "venue_room_maps",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    ImageVersion = table.Column<Guid>(type: "uuid", nullable: true),
                    MarkersJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_venue_room_maps", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "venue_room_map_images",
                columns: table => new
                {
                    MapId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Bytes = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_venue_room_map_images", x => x.MapId);
                    table.ForeignKey(
                        name: "FK_venue_room_map_images_venue_room_maps_MapId",
                        column: x => x.MapId,
                        principalTable: "venue_room_maps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Add catalogue entries without changing existing role grants.
            migrationBuilder.Sql(
                """
                INSERT INTO privileges ("Name", "Key")
                SELECT v.name, v.key FROM (VALUES
                    ('View Room', 'room_view'),
                    ('Edit Room', 'room_edit'),
                    ('Edit Venue Maps', 'room_map_edit')
                ) AS v(name, key)
                WHERE NOT EXISTS (SELECT 1 FROM privileges p WHERE p."Key" = v.key);
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM role_privileges
                WHERE "PrivilegeId" IN (SELECT "Id" FROM privileges WHERE "Key" = 'room_map_edit');

                DELETE FROM privileges WHERE "Key" = 'room_map_edit';
                """
            );

            migrationBuilder.DropTable(
                name: "venue_room_map_images");

            migrationBuilder.DropTable(
                name: "venue_room_maps");
        }
    }
}
