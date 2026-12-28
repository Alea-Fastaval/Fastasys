using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Finance.Persistence.Migrations
{
    public partial class AdoptExistingFinance : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $finance$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228162800_TransferFinanceOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Finance.';
                    END IF;

                    PERFORM "Year", "ScopeId", "AreaId", "Stamp", "Stage", "WorkingLines", "ApprovedRevision" FROM festival_budgets LIMIT 0;
                    PERFORM "Year", "ScopeId", "Number", "Version", "Action", "Lines", "ActorId", "AtUtc", "Note" FROM festival_budget_revisions LIMIT 0;
                    PERFORM "Id", "Year", "Stamp", "Date", "Description", "Purchaser", "Note", "Amount", "IsPersonalExpense", "CreatedBy", "CreatedAtUtc", "PostedBy", "PostedAtUtc", "VoidedBy", "VoidedAtUtc", "VoidReason", "ReimbursementRecordedBy", "ReimbursedOn" FROM festival_receipts LIMIT 0;
                    PERFORM "ReceiptId", "ScopeId", "BudgetLineId", "BudgetVersion", "Post", "LineTitle", "Amount" FROM festival_receipt_allocations LIMIT 0;
                    PERFORM "ReceiptId", "Bytes", "Extension" FROM festival_receipt_attachments LIMIT 0;
                END;
                $finance$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original legacy migrations created these tables; rollback only removes the marker.
        }
    }
}
