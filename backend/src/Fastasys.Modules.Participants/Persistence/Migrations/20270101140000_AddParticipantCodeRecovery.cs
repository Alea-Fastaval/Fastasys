using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Participants.Persistence.Migrations;

public partial class AddParticipantCodeRecovery : AdoptExistingParticipantCore
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "participant_code_recoveries",
            columns: table => new
            {
                ParticipantId = table.Column<int>(type: "integer", nullable: false),
                SubmissionId = table.Column<int>(type: "integer", nullable: false),
                ReleaseVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CredentialVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ProtectedSnapshot = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_participant_code_recoveries", row => row.ParticipantId);
                table.ForeignKey("FK_participant_code_recoveries_participants_ParticipantId", row => row.ParticipantId, "participants", "Id", onDelete: ReferentialAction.Cascade);
            });
        migrationBuilder.CreateIndex("IX_participant_code_recoveries_TokenHash", "participant_code_recoveries", "TokenHash", unique: true);
        migrationBuilder.CreateIndex("IX_participant_code_recoveries_ExpiresAt", "participant_code_recoveries", "ExpiresAt");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("participant_code_recoveries");
}
