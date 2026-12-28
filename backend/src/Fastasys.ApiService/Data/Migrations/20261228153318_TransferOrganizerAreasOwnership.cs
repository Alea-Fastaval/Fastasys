using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class TransferOrganizerAreasOwnership : TransferVotingOwnership
    {
        // The three existing organizer area tables are adopted without changing their schema or data.
        protected override void Up(MigrationBuilder migrationBuilder) { }
        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
