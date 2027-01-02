using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Participants.Persistence.Migrations;

public partial class AddParticipantSignupAccess : AddParticipantCodeRecovery
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "participant_signup_access_links",
            columns: table => new
            {
                ParticipantId = table.Column<int>(type: "integer", nullable: false),
                ReleaseVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CredentialVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ProtectedToken = table.Column<string>(type: "text", nullable: true),
                ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_participant_signup_access_links", row => row.ParticipantId);
                table.ForeignKey("FK_participant_signup_access_links_participants_ParticipantId", row => row.ParticipantId, "participants", "Id", onDelete: ReferentialAction.Cascade);
            });
        migrationBuilder.CreateIndex("IX_participant_signup_access_links_TokenHash", "participant_signup_access_links", "TokenHash", unique: true);
        migrationBuilder.CreateIndex("IX_participant_signup_access_links_ExpiresAt", "participant_signup_access_links", "ExpiresAt");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("participant_signup_access_links");
}
