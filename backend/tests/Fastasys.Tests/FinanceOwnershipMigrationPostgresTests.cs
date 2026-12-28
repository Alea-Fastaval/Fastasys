using Fastasys.ApiService.Data;
using Fastasys.Modules.Finance.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class FinanceOwnershipMigrationPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveBudgetAndReceiptTablesAndRows()
    {
        const string previousOwnership = "20261228153318_TransferOrganizerAreasOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var ids = await TableIdentities();
        Assert.Equal(5, ids.Length);
        await using var finance = new FinanceDbContext(database.FinanceOptions);
        var budget = new FestivalBudget { Year = 2027, ScopeId = 0, Stamp = Guid.NewGuid() };
        var receipt = new FestivalReceipt { Year = 2027, Description = "Existing receipt", Purchaser = "Example", Date = new(2027, 3, 24), Amount = 50, CreatedAtUtc = DateTime.UtcNow, Stamp = Guid.NewGuid() };
        finance.AddRange(budget, receipt);
        await finance.SaveChangesAsync(ct);
        finance.FestivalReceiptAttachments.Add(new FestivalReceiptAttachment { ReceiptId = receipt.Id, Bytes = [1, 2, 3], Extension = "pdf" });
        await finance.SaveChangesAsync(ct);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => finance.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await finance.Database.MigrateAsync(ct);
        Assert.False(finance.Database.HasPendingModelChanges());
        Assert.Equal(ids, await TableIdentities());
        Assert.Equal(budget.Stamp, await finance.FestivalBudgets.Select(row => row.Stamp).SingleAsync(ct));
        Assert.Equal(receipt.Description, await finance.FestivalReceipts.Select(row => row.Description).SingleAsync(ct));
        Assert.Equal(new byte[] { 1, 2, 3 }, await finance.FestivalReceiptAttachments.Select(row => row.Bytes).SingleAsync(ct));
        await finance.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(ids, await TableIdentities());
        Assert.Equal(50m, await finance.FestivalReceipts.Select(row => row.Amount).SingleAsync(ct));
        Assert.Equal(1, await finance.FestivalReceiptAttachments.CountAsync(ct));

        Task<long[]> TableIdentities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('festival_budgets', 'festival_budget_revisions', 'festival_receipts', 'festival_receipt_allocations', 'festival_receipt_attachments') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
