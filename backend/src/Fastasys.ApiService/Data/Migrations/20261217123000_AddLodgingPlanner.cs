using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

namespace Fastasys.ApiService.Data.Migrations;

[DbContext(typeof(FastasysDbContext))]
[Migration("20261217123000_AddLodgingPlanner")]
public sealed class AddLodgingPlanner : Migration
{
    internal const string RoomDefaultFilter = """ "IsDefaultLodgingRoom" """;
    internal const string RoomTypeConstraint = """
        ("LodgingRoomType" IS NULL OR "LodgingRoomType" IN ('regular', 'sober', 'youth', 'organizer', 'family'))
        AND (NOT "IsDefaultLodgingRoom" OR ("AllowsSleeping" AND "SleepingCapacity" > 0
            AND "LodgingRoomType" IS NOT NULL AND "LodgingRoomType" = 'regular'))
        """;

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>("IsDefaultLodgingRoom", "Rooms", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<string>("LodgingRoomType", "Rooms", type: "character varying(16)", maxLength: 16, nullable: true);
        migrationBuilder.AddCheckConstraint("CK_Rooms_LodgingType", "Rooms", RoomTypeConstraint);
        migrationBuilder.CreateIndex("IX_Rooms_IsDefaultLodgingRoom", "Rooms", "IsDefaultLodgingRoom",
            unique: true, filter: RoomDefaultFilter);

        migrationBuilder.CreateTable(
            "lodging_assignments",
            table => new
            {
                ParticipantId = table.Column<int>(type: "integer", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                RoomId = table.Column<int>(type: "integer", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_lodging_assignments", row => new { row.ParticipantId, row.Date });
                table.ForeignKey("FK_lodging_assignments_participants_ParticipantId", row => row.ParticipantId,
                    principalTable: "participants", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_lodging_assignments_Rooms_RoomId", row => row.RoomId,
                    principalTable: "Rooms", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_lodging_assignments_RoomId_Date", "lodging_assignments", new[] { "RoomId", "Date" });

        migrationBuilder.CreateTable(
            "lodging_groups",
            table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                EditionStart = table.Column<DateOnly>(type: "date", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_lodging_groups", row => row.Id));
        migrationBuilder.CreateTable(
            "lodging_group_members",
            table => new
            {
                EditionStart = table.Column<DateOnly>(type: "date", nullable: false),
                ParticipantId = table.Column<int>(type: "integer", nullable: false),
                GroupId = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_lodging_group_members", row => new { row.EditionStart, row.ParticipantId });
                table.ForeignKey("FK_lodging_group_members_lodging_groups_GroupId", row => row.GroupId,
                    principalTable: "lodging_groups", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_lodging_group_members_participants_ParticipantId", row => row.ParticipantId,
                    principalTable: "participants", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            });
        migrationBuilder.CreateIndex("IX_lodging_group_members_GroupId", "lodging_group_members", "GroupId");
        migrationBuilder.CreateIndex("IX_lodging_group_members_ParticipantId", "lodging_group_members", "ParticipantId");

        migrationBuilder.Sql(
            """
            INSERT INTO privileges ("Name", "Key")
            SELECT catalog.name, catalog.key
            FROM (VALUES ('View lodging', 'lodging_view'), ('Edit lodging', 'lodging_edit')) AS catalog(name, key)
            WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = catalog.key);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("lodging_assignments");
        migrationBuilder.DropTable("lodging_group_members");
        migrationBuilder.DropTable("lodging_groups");
        migrationBuilder.DropIndex("IX_Rooms_IsDefaultLodgingRoom", "Rooms");
        migrationBuilder.DropCheckConstraint("CK_Rooms_LodgingType", "Rooms");
        migrationBuilder.DropColumn("IsDefaultLodgingRoom", "Rooms");
        migrationBuilder.DropColumn("LodgingRoomType", "Rooms");
        // Preserve the catalog entries and their role assignments on rollback.
    }
}
