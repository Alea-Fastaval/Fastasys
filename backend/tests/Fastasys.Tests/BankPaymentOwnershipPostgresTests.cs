using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Payments.Bank;
using PaymentsDbContext = Fastasys.Modules.Payments.Persistence.PaymentsDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Tests;

public sealed class BankPaymentOwnershipPostgresTests
{
    private sealed record Actor(int? Id) : IAuditRequest
    {
        int? IAuditRequest.Actor => Id;
    }

    [PostgresFact]
    public async Task AdoptionAndSharedBankBalanceConflictRollBackLedgerAndAudit()
    {
        const string previousOwnership = "20261228190601_TransferHostedPaymentOwnership";
        const string previousModule = "20261228190604_AdoptExistingHostedPayments";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        var legacy = host.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var now = new DateTime(2027, 3, 25, 12, 0, 0, DateTimeKind.Utc);
        var person = new Participant { FirstName = "Synthetic", AmountPaid = 100 };
        host.Participants.Add(person);
        await host.SaveChangesAsync(ct);
        var payment = new ParticipantBankPayment
        {
            ParticipantId = person.Id,
            FestivalYear = 2027,
            BookingDate = new(2027, 3, 24),
            BankReference = "old",
            NormalizedReference = "OLD",
            Amount = 100,
            RecordedAt = now,
            RecordedBy = 17
        };
        host.ParticipantBankPayments.Add(payment);
        await host.SaveChangesAsync(ct);
        var identity = await Identity();

        await using var owner = new PaymentsDbContext(database.PaymentsOptions, new Actor(17));
        var migrator = owner.GetService<IMigrator>();
        await migrator.MigrateAsync(previousModule, ct);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        Assert.False(host.Database.HasPendingModelChanges());
        Assert.Equal(identity, await Identity());
        var ledger = new BankPaymentLedger(owner, new Actor(17));
        Assert.Equal(payment.Id, Assert.Single(await ledger.ListAsync(person.Id, ct)).Id);

        await using (var competing = new FastasysDbContext(database.Options))
        {
            var current = await competing.Participants.SingleAsync(row => row.Id == person.Id, ct);
            current.AmountPaid = 120;
            await competing.SaveChangesAsync(ct);
        }
        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            await ledger.RecordAsync(person.Id, new(2027, new(2027, 3, 24), "new", 25, 0, null, 17, now), transaction.GetDbTransaction(), ct);
            Assert.Equal(2, await host.ParticipantBankPayments.CountAsync(ct));
            Assert.Contains(await host.AuditEntries.AsNoTracking().ToListAsync(ct), row => row.TargetType == "bankPayment" && row.Action == "create");
            person.AmountPaid += 25;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => host.SaveChangesAsync(ct));
            await transaction.RollbackAsync(ct);
        }
        host.ChangeTracker.Clear();
        Assert.Equal(120, (await host.Participants.AsNoTracking().SingleAsync(ct)).AmountPaid);
        Assert.Single(await ledger.ListAsync(person.Id, ct));
        Assert.Empty(await host.AuditEntries.AsNoTracking().ToListAsync(ct));

        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            var reversed = await ledger.ReverseAsync(person.Id, payment.Id, 17, "Test", now, transaction.GetDbTransaction(), ct);
            Assert.NotNull(reversed.ReversedAt);
            await transaction.RollbackAsync(ct);
        }
        Assert.Null((await ledger.FindAsync(person.Id, payment.Id, ct))!.ReversedAt);
        Assert.Empty(await host.AuditEntries.AsNoTracking().ToListAsync(ct));
        await migrator.MigrateAsync(previousModule, ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identity, await Identity());
        Assert.Equal(payment.Id, (await host.ParticipantBankPayments.AsNoTracking().SingleAsync(ct)).Id);

        Task<long> Identity() => host.Database.SqlQueryRaw<long>("""SELECT oid::bigint AS "Value" FROM pg_class WHERE relname = 'participant_bank_payments'""").SingleAsync(ct);
    }
}
