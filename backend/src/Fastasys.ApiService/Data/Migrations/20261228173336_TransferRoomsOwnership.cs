using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class TransferRoomsOwnership : TransferWearOwnership
    {
        // Rooms adopts existing room, attribute, attachment and map tables without DDL.
        protected override void Up(MigrationBuilder migrationBuilder) { }
        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
