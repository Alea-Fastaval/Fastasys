using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using PaymentsDbContext = Fastasys.Modules.Payments.Persistence.PaymentsDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class HostedPaymentOwnershipPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveExistingPaymentAndUniquePendingGuard()
    {
        const string previousOwnership = "20261228185617_TransferActivityRunSeatOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        var legacy = host.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var person = new Participant { FirstName = "Synthetic", AmountPaid = 100 };
        var payment = new Payment
        {
            Participant = person,
            Amount = 600,
            TransactionId = "legacy-reference",
            PaymentProvider = "ForeningLet",
            ProviderAccountReference = "fixture",
            ProviderMemberId = "member",
            ProviderInvoiceId = "invoice"
        };
        host.Payments.Add(payment);
        await host.SaveChangesAsync(ct);
        var identity = await Identity();

        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        Assert.False(host.Database.HasPendingModelChanges());
        Assert.Equal(identity, await Identity());
        var row = await owner.Payments.AsNoTracking().SingleAsync(ct);
        Assert.Equal(payment.Id, row.Id);
        Assert.Equal("invoice", row.ProviderInvoiceId);
        Assert.Equal("legacy-reference", row.TransactionId);
        Assert.Equal(600, row.Amount);
        owner.Payments.Add(new Fastasys.Modules.Payments.Persistence.Payment { ParticipantId = person.Id, Amount = 600, TransactionId = "other", PaymentProvider = "ForeningLet" });
        await Assert.ThrowsAsync<DbUpdateException>(() => owner.SaveChangesAsync(ct));
        owner.ChangeTracker.Clear();
        await owner.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identity, await Identity());
        Assert.Equal(payment.Id, (await host.Payments.AsNoTracking().SingleAsync(ct)).Id);
        Assert.Equal(100, (await host.Participants.AsNoTracking().SingleAsync(ct)).AmountPaid);

        Task<long> Identity() => host.Database.SqlQueryRaw<long>("""SELECT oid::bigint AS "Value" FROM pg_class WHERE relname = 'Payments'""").SingleAsync(ct);
    }

    [PostgresFact]
    public async Task ReceiptMigrationLeavesHistoricalCompletedPaymentUntargetedAndRollsBackWithoutLosingMoney()
    {
        const string previous = "20261228212458_AddHostedInvoiceClosure";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        await owner.GetService<IMigrator>().MigrateAsync(previous, ct);
        await using var host = new FastasysDbContext(database.Options);
        var person = new Participant { FirstName = "Historical synthetic", AmountPaid = 250 };
        var paid = new Payment
        {
            Participant = person,
            PaymentProvider = "ForeningLet",
            Amount = 250,
            Status = PaymentStatus.Completed,
            TransactionId = "historical-paid",
            ProviderAccountReference = "fixture",
            ProviderMemberId = "test-member",
            ProviderInvoiceId = "test-invoice",
            CompletedAt = DateTime.UtcNow
        };
        host.Payments.Add(paid);
        await host.SaveChangesAsync(ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        var persisted = await owner.Payments.AsNoTracking().SingleAsync(ct);
        Assert.Equal(PaymentStatus.Completed, persisted.Status);
        Assert.Equal(250, persisted.Amount);
        Assert.Null(persisted.ReceiptMailState);
        Assert.Null(persisted.ProtectedReceiptSnapshot);
        await owner.GetService<IMigrator>().MigrateAsync(previous, ct);
        Assert.Equal(250, (await host.Participants.AsNoTracking().SingleAsync(ct)).AmountPaid);
        Assert.Equal(PaymentStatus.Completed, (await host.Payments.AsNoTracking().SingleAsync(ct)).Status);
        await owner.Database.MigrateAsync(ct);
        Assert.Null((await owner.Payments.AsNoTracking().SingleAsync(ct)).ReceiptMailState);
    }

}
