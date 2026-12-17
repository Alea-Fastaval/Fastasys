using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.ApiService.Data.Migrations;

[DbContext(typeof(FastasysDbContext))]
[Migration("20261217003000_AddBoardgameVoteViewPrivilege")]
public sealed class AddBoardgameVoteViewPrivilege : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO privileges ("Name", "Key")
            SELECT 'Board-game judge', 'boardgame_vote_view'
            WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = 'boardgame_vote_view');

            UPDATE privileges SET "Name" = 'Scenario judge' WHERE "Key" = 'scenario_vote_jury';
            """
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve the catalog entry and its role assignments on rollback.
    }
}
