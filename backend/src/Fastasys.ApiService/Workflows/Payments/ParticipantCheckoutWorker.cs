using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.ReadProjections.Payments;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Workflows.Payments;

public sealed class ParticipantCheckoutProcessor(IParticipantCheckoutQueue queue, IHostedPaymentOperations payments,
    ParticipantCheckoutFacts facts, ILogger<ParticipantCheckoutProcessor> logger)
{
    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        if (!queue.Enabled) return false;
        var lease = await queue.ClaimAsync(ct);
        if (lease is null) return false;

        try
        {
            await using var fence = await queue.TryAcquirePreparationAsync(lease, ct);
            if (fence is null)
            {
                await queue.CompleteAsync(lease, ParticipantCheckoutState.Unavailable, null, null, "preparationBusy", ct);
                return true;
            }
            var current = await facts.ReadAsync(lease.ParticipantId, lease.SubmissionId, ct);
            if (current is null)
            {
                await queue.CompleteAsync(lease, ParticipantCheckoutState.Unavailable, null, null, "signupChanged", ct);
                return true;
            }
            if (current.Amount == 0)
            {
                await queue.CompleteAsync(lease, ParticipantCheckoutState.Settled, null, 0, null, ct);
                return true;
            }

            var participant = current.Participant;
            var result = await payments.PrepareParticipantAsync(participant.Id, lease.SubmissionId, current.Summary.Paid, current.Amount,
                new PaymentContact(participant.FirstName, participant.LastName, participant.Email, participant.PhoneNumber), ct);
            if (result.Body is not HostedPaymentResponse checkout)
            {
                // In-flight/ambiguous provider writes are never automatically recreated.
                await queue.CompleteAsync(lease, ParticipantCheckoutState.ReviewRequired, null, current.Amount,
                    result.Reason ?? "paymentReviewRequired", ct);
                return true;
            }
            // A signup may legitimately be edited while a slow external provider is processing.
            // Never publish that checkout if the current version/balance/eligibility has changed.
            var latest = await facts.ReadAsync(lease.ParticipantId, lease.SubmissionId, ct);
            var usable = latest is not null && latest.Amount == checkout.Amount;
            await queue.CompleteAsync(lease, usable ? ParticipantCheckoutState.Ready : ParticipantCheckoutState.ReviewRequired,
                checkout.TransactionId, checkout.Amount, usable ? null : "balanceOrSignupChanged", ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Leave the lease to expire. Checkout preparation has committed its pre-POST
            // stage, so a resumed worker never blindly repeats an uncertain provider POST.
            throw;
        }
        catch
        {
            // Do not log exceptions that may contain provider response data or protected link material.
            logger.LogWarning("Participant checkout processing failed; the durable lease will be recovered");
            return true;
        }
    }
}

internal sealed class ParticipantCheckoutWorker(IServiceScopeFactory scopes, IOptions<ParticipantCheckoutOptions> settings,
    IHostEnvironment environment, ILogger<ParticipantCheckoutWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Value.Allows(environment)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<ParticipantCheckoutProcessor>();
                if (!await processor.ProcessOneAsync(stoppingToken))
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch
            {
                logger.LogWarning("Participant checkout worker could not claim a job; waiting before retry");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
