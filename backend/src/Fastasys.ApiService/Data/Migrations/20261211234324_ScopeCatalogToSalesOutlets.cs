using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class ScopeCatalogToSalesOutlets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Stock",
                table: "Products",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "OutletId",
                table: "Products",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Sku",
                table: "Products",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SalesOutlets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "text", nullable: false),
                    NormalizedName = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesOutlets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalesOutletMembers",
                columns: table => new
                {
                    OutletId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Role = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesOutletMembers", x => new { x.OutletId, x.UserId });
                    table.ForeignKey(
                        name: "FK_SalesOutletMembers_SalesOutlets_OutletId",
                        column: x => x.OutletId,
                        principalTable: "SalesOutlets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SalesOutletMembers_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // All pre-existing products belonged to the old single kiosk. Sales still
            // reference the same products; never seed outlets, members or stock in an empty database.
            migrationBuilder.Sql(
                """
                INSERT INTO "SalesOutlets" ("Name", "NormalizedName", "Description", "IsActive")
                SELECT 'Kiosk', 'KIOSK', '', TRUE
                WHERE EXISTS (SELECT 1 FROM "Products");

                UPDATE "Products"
                SET "OutletId" = (SELECT "Id" FROM "SalesOutlets" WHERE "NormalizedName" = 'KIOSK');
                """
            );

            migrationBuilder.AlterColumn<int>(
                name: "OutletId",
                table: "Products",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Products_OutletId_Sku",
                table: "Products",
                columns: new[] { "OutletId", "Sku" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesOutletMembers_UserId",
                table: "SalesOutletMembers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesOutlets_NormalizedName",
                table: "SalesOutlets",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Products_SalesOutlets_OutletId",
                table: "Products",
                column: "OutletId",
                principalTable: "SalesOutlets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rollback is lossless for the original catalog, but not after outlet setup
            // or when staff have recorded an unknown opening count (legacy requires a number).
            migrationBuilder.Sql(
                """
                DO $rollback$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "SalesOutletMembers")
                        OR EXISTS (
                            SELECT 1 FROM "SalesOutlets"
                            WHERE "Name" <> 'Kiosk' OR "NormalizedName" <> 'KIOSK'
                                OR "Description" <> '' OR NOT "IsActive"
                        )
                        OR EXISTS (SELECT 1 FROM "Products" WHERE "Stock" IS NULL OR "Sku" IS NOT NULL)
                    THEN
                        RAISE EXCEPTION 'Cannot remove sales outlet scoping without losing recorded outlet data.';
                    END IF;
                END;
                $rollback$;
                """
            );

            migrationBuilder.DropForeignKey(
                name: "FK_Products_SalesOutlets_OutletId",
                table: "Products");

            migrationBuilder.DropTable(
                name: "SalesOutletMembers");

            migrationBuilder.DropTable(
                name: "SalesOutlets");

            migrationBuilder.DropIndex(
                name: "IX_Products_OutletId_Sku",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "OutletId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Sku",
                table: "Products");

            migrationBuilder.AlterColumn<int>(
                name: "Stock",
                table: "Products",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
