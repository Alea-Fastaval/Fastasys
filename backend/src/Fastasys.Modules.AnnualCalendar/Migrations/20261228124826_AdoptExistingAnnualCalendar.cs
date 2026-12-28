using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.AnnualCalendar.Migrations
{
    public partial class AdoptExistingAnnualCalendar : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The original AddAnnualCalendar migration already creates this table on new and existing databases.
            // Fail rather than mark the baseline applied if the expected table/columns are missing.
            migrationBuilder.Sql("""
                DO $calendar$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228124823_TransferAnnualCalendarOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before AnnualCalendar.';
                    END IF;

                    PERFORM "Id", "Year", "TitleDa", "TitleEn", "DescriptionDa", "DescriptionEn", "Category",
                            "StartDate", "EndDate", "StartTime", "IsPublic", "Stamp"
                    FROM annual_calendar_entries LIMIT 0;
                END;
                $calendar$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only remove this migration's history entry; the table belongs to the earlier API history.
        }
    }
}
