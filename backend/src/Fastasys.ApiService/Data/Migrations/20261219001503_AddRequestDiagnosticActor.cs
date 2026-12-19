using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRequestDiagnosticActor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(name: "ActorUserId", table: "logEntries", type: "integer", nullable: true);

            migrationBuilder.CreateIndex(name: "IX_logEntries_ActorUserId", table: "logEntries", column: "ActorUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_logEntries_ActorUserId", table: "logEntries");

            migrationBuilder.DropColumn(name: "ActorUserId", table: "logEntries");
        }
    }
}
