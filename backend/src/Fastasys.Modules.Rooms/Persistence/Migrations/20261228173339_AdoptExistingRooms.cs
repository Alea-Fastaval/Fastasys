using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Rooms.Persistence.Migrations
{
    public partial class AdoptExistingRooms : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $rooms$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228173336_TransferRoomsOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Rooms.';
                    END IF;
                    PERFORM "Id", "Name", "NameKey", "Type", "OptionsJson" FROM "RoomAttributeDefinitions" LIMIT 0;
                    PERFORM "Id", "Name", "Location", "Capacity", "IsBookable", "AllowsSleeping", "SleepingCapacity", "LodgingRoomType", "IsDefaultLodgingRoom", "Description" FROM "Rooms" LIMIT 0;
                    PERFORM "Id", "Version", "ImageVersion", "MarkersJson" FROM "venue_room_maps" LIMIT 0;
                    PERFORM "Id", "RoomId", "FileName", "ContentType", "Size", "UpdatedAt", "Bytes" FROM "room_attachments" LIMIT 0;
                    PERFORM "RoomId", "DefinitionId", "BooleanValue", "IntegerValue", "TextValue" FROM "RoomAttributeValues" LIMIT 0;
                    PERFORM "MapId", "ContentType", "Bytes" FROM "venue_room_map_images" LIMIT 0;
                END;
                $rooms$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
