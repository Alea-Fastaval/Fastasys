using System.Data;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.ReadProjections.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.Workflows.Payments;

public sealed class HostedPaymentReconciliationProcessor(IHostedPaymentReconciliation payments, ParticipantCheckoutFacts facts,
    IParticipantCoreWrites participants, FastasysDbContext db, TimeProvider clock, ILogger<HostedPaymentReconciliationProcessor> logger, PaymentReceiptCapture? receiptCapture = null)
{
    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        if (!payments.Enabled || await payments.ClaimAsync(ct) is not { } candidate) return false;
        PaymentEvidence evidence;
        try { evidence = await payments.ReadEvidenceAsync(candidate, ct); }
        catch (HostedPaymentProviderException) { return true; } // Read-only retry after the reserved interval.
        if (evidence == PaymentEvidence.AwaitingPayment) return true;
        if (evidence != PaymentEvidence.ExactPaymentObserved)
        {
            await payments.MarkReviewAsync(candidate, "paymentHistoryReviewRequired", ct);
            return true;
        }

        // Recheck the latest signup, actual price and expected balance in one PostgreSQL
        // snapshot before applying the verified receipt. Any conflict rolls back both writes.
        var mismatched = false;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var view = await facts.ReadAsync(candidate.ParticipantId, candidate.SubmissionId, ct);
            if (view is null || view.Amount != candidate.Amount || view.Summary.Paid != candidate.ExpectedAmountPaid)
                mismatched = true;
            else if (await payments.CompleteAsync(candidate, tx.GetDbTransaction(), ct, receiptCapture?.Prepare(candidate, view)))
            {
                await participants.ApplyPaymentBalanceAsync(candidate.ParticipantId, candidate.ExpectedAmountPaid, null,
                    candidate.Amount, clock.GetUtcNow().UtcDateTime, tx.GetDbTransaction(), ct);
                await tx.CommitAsync(ct);
                logger.LogInformation("Verified provider payment recorded for participant {ParticipantId}", candidate.ParticipantId);
                return true;
            }
        }
        catch (DbUpdateConcurrencyException) { mismatched = true; }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.SerializationFailure) { return true; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure }) { return true; }
        if (mismatched) await payments.MarkReviewAsync(candidate, "balanceOrSignupChanged", ct);
        return true;
    }
}

internal sealed class HostedPaymentReconciliationWorker(IServiceScopeFactory scopes, IOptions<ParticipantCheckoutOptions> settings,
    IHostEnvironment environment, ILogger<HostedPaymentReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Value.Allows(environment) || !settings.Value.EnableVerifiedReconciliation) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<HostedPaymentReconciliationProcessor>().ProcessOneAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch { logger.LogWarning("Hosted payment reconciliation will retry its queue check"); }
            // Even a large signup wave cannot cause a tight loop over provider history.
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}
