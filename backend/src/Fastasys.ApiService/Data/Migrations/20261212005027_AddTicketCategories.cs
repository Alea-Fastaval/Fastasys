using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTicketCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TicketCategoryId",
                table: "ticket_types",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ticket_categories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    NameDa = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NameEn = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ticket_categories", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ticket_types_TicketCategoryId",
                table: "ticket_types",
                column: "TicketCategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_ticket_types_ticket_categories_TicketCategoryId",
                table: "ticket_types",
                column: "TicketCategoryId",
                principalTable: "ticket_categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ticket_types_ticket_categories_TicketCategoryId",
                table: "ticket_types");

            migrationBuilder.DropTable(
                name: "ticket_categories");

            migrationBuilder.DropIndex(
                name: "IX_ticket_types_TicketCategoryId",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "TicketCategoryId",
                table: "ticket_types");
        }
    }
}
