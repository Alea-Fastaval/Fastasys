using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddParticipantBankPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO privileges ("Name", "Key")
                SELECT 'Manage participant bank payments (Alea finance)', 'finance_participant_payment_manage'
                WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = 'finance_participant_payment_manage')
                """
            );

            migrationBuilder.CreateTable(
                name: "participant_bank_payments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ParticipantId = table.Column<int>(type: "integer", nullable: false),
                    FestivalYear = table.Column<int>(type: "integer", nullable: false),
                    BookingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    BankReference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NormalizedReference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Amount = table.Column<int>(type: "integer", nullable: false),
                    BankFee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RecordedBy = table.Column<int>(type: "integer", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReversedBy = table.Column<int>(type: "integer", nullable: true),
                    ReversedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_participant_bank_payments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_participant_bank_payments_participants_ParticipantId",
                        column: x => x.ParticipantId,
                        principalTable: "participants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_participant_bank_payments_FestivalYear_NormalizedReference",
                table: "participant_bank_payments",
                columns: new[] { "FestivalYear", "NormalizedReference" },
                unique: true,
                filter: "\"ReversedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_participant_bank_payments_ParticipantId",
                table: "participant_bank_payments",
                column: "ParticipantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM participant_bank_payments) THEN
                        RAISE EXCEPTION 'Cannot drop the participant payment audit while bank records exist';
                    END IF;
                END;
                $$;
                DELETE FROM role_privileges
                WHERE "PrivilegeId" IN (SELECT "Id" FROM privileges WHERE "Key" = 'finance_participant_payment_manage');
                DELETE FROM privileges WHERE "Key" = 'finance_participant_payment_manage';
                """
            );

            migrationBuilder.DropTable(
                name: "participant_bank_payments");
        }
    }
}
