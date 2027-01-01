using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.ReadProjections.Signup;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Workflows.Signup;

public sealed record SignupCodeRecoverySnapshot(int SubmissionId, string Token, string Recipient, string FirstName, string Language);

public sealed class SignupCodeRecovery(FastasysDbContext db, IParticipantCodeRecovery recovery, ITemplateMailSender sender,
    IDataProtectionProvider protection, TimeProvider clock, IOptions<SignupConfirmationMailOptions> options, IHostEnvironment environment,
    SignupStatusReader status, ILogger<SignupCodeRecovery> logger)
{
    internal const string TemplateKey = "participant-code-recovery";
    private bool Enabled => options.Value.AllowsDelivery(environment) && options.Value.HasDeliveryConfiguration && sender.IsConfigured;
    internal static IDataProtector Protector(IDataProtectionProvider provider, int participantId) =>
        provider.CreateProtector("Fastasys.Signup.CodeRecovery.v1", participantId.ToString(CultureInfo.InvariantCulture));

    public async Task RequestAsync(int participantId, string? email, CancellationToken ct)
    {
        var started = Stopwatch.StartNew();
        try
        {
            // Always create the same cryptographic material and look up the supplied ID independently of the address.
            // No mismatch creates a row or changes a password/lock. Delivery is asynchronous.
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var tokenHash = ParticipantCodeRecoverySecurity.TokenHash(token);
            var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId, ct);
            var submission = await LatestAsync(participantId, ct);
            var address = participant is not null && submission is not null ? SignupRecipientFacts.AuthorizedRecipient(participant, submission) : null;
            var presented = email is { Length: <= 512 } ? email.Trim() : "";
            var matches = ParticipantCodeRecoverySecurity.Equal(address?.ToUpperInvariant() ?? "", presented.ToUpperInvariant());
            if (!Enabled || await CurrentReleaseAsync(ct) is not { } release || participant is null || submission is null || address is null || !matches
                || !ParticipantCodeRecoverySecurity.Eligible(participant)) return;
            var snapshot = new SignupCodeRecoverySnapshot(submission.Id, token, address, participant.FirstName,
                submission.Language == "en" || participant.PreferredLanguage != PreferredLanguage.Danish ? "en" : "da");
            var encrypted = Protector(protection, participantId).Protect(JsonSerializer.Serialize(snapshot));
            await recovery.QueueAsync(participantId, submission.Id, release, address, ParticipantCodeRecoverySecurity.Version(participant), tokenHash, encrypted,
                clock.GetUtcNow().UtcDateTime, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            // Identical response even on an unavailable key store/queue; never log addresses, identifiers, codes or tokens.
            logger.LogWarning("Signup code recovery could not be queued");
        }
        finally
        {
            // Database existence, email mismatch and rate-limited accounts share the same bounded response floor.
            var delay = TimeSpan.FromMilliseconds(350 + RandomNumberGenerator.GetInt32(50)) - started.Elapsed;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
        }
    }

    public async Task<bool> SendOneAsync(CancellationToken ct)
    {
        if (!Enabled || await CurrentReleaseAsync(ct) is not { } release) return false;
        if (await recovery.ClaimAsync(clock.GetUtcNow().UtcDateTime, ct) is not { } lease) return false;
        try
        {
            if (lease.ReleaseVersion != release) { await recovery.InvalidateAsync(lease, ct); return true; }
            var snapshot = JsonSerializer.Deserialize<SignupCodeRecoverySnapshot>(Protector(protection, lease.ParticipantId).Unprotect(lease.ProtectedSnapshot));
            var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == lease.ParticipantId, ct);
            var submission = await LatestAsync(lease.ParticipantId, ct);
            if (snapshot is null || snapshot.Language is not ("da" or "en") || participant is null || submission?.Id != snapshot.SubmissionId || snapshot.SubmissionId != lease.SubmissionId
                || SignupRecipientFacts.AuthorizedRecipient(participant, submission) != snapshot.Recipient
                || !ParticipantCodeRecoverySecurity.Equal(ParticipantCodeRecoverySecurity.TokenHash(snapshot.Token), lease.TokenHash))
            {
                await recovery.InvalidateAsync(lease, ct);
                return true;
            }
            var link = new Uri(SignupConfirmationMailOptions.Origin(options.Value.PublicBaseUrl)!, "/signup/recovery#token=" + snapshot.Token).AbsoluteUri;
            var values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["firstName"] = snapshot.FirstName,
                ["resetLink"] = link,
                ["expiresAt"] = lease.ExpiresAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
            };
            if (!await sender.CanRenderAsync(TemplateKey, snapshot.Language, values, ct)
                || await CurrentReleaseAsync(ct) != lease.ReleaseVersion
                || !await recovery.IsCurrentAsync(lease, clock.GetUtcNow().UtcDateTime, ct))
            {
                await recovery.InvalidateAsync(lease, ct);
                return true;
            }
            // SMTP can accept a message even when delivery reports failure. The claimed snapshot
            // is already gone, and the verifier expires naturally; never retry the mail.
            await sender.SendAsync(TemplateKey, snapshot.Language, snapshot.Recipient, values, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { logger.LogWarning("Signup code recovery mail delivery could not be confirmed"); }
        return true;
    }

    public async Task<ParticipantCodeRecoveryResult?> RedeemAsync(string? token, CancellationToken ct)
    {
        if (token is not { Length: 64 } || !token.All(Uri.IsHexDigit) || await CurrentReleaseAsync(ct) is null) return null;
        var hash = ParticipantCodeRecoverySecurity.TokenHash(token);
        var now = clock.GetUtcNow().UtcDateTime;
        if (await recovery.FindAsync(hash, now, ct) is not { } target) return null;
        // Confirmation and manual Junior offers also lock the participant before committing a newer
        // signup revision. Validate the canonical address/revision after taking that lock, then
        // enlist the owning participant store and consume the challenge in the same transaction.
        if (!db.Database.IsNpgsql()) return null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM participants WHERE \"Id\" = {target.ParticipantId} FOR UPDATE", ct);
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == target.ParticipantId, ct);
        var submission = await LatestAsync(target.ParticipantId, ct);
        if (participant is null || submission?.Id != target.SubmissionId || SignupRecipientFacts.AuthorizedRecipient(participant, submission) is null
            || await CurrentReleaseAsync(ct) != target.ReleaseVersion)
            return null;
        var result = await recovery.RedeemAsync(target, hash, clock.GetUtcNow().UtcDateTime, tx.GetDbTransaction(), ct);
        if (result is not null) await tx.CommitAsync(ct);
        return result;
    }

    private async Task<string?> CurrentReleaseAsync(CancellationToken ct)
    {
        var current = await status.ReadAsync(ct);
        if (!current.PublicSignupReleased || (!current.IsSignupOpen && !current.IsSignupFinished)) return null;
        var module = await db.SignupConfigModules.AsNoTracking().SingleOrDefaultAsync(m => m.Key == SignupPublicRelease.Key, ct);
        var release = SignupPublicRelease.Read(module?.Revision ?? 0, module?.Definition);
        var settings = await db.SignupSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == SignupSettings.SingletonId, ct);
        return release.AppliesTo(settings?.DatesRevision ?? 0, current.ConventionStart?.Year)
            ? FormattableString.Invariant($"{release.Revision}:{release.DatesRevision}:{release.Year}") : null;
    }

    private Task<SignupSubmission?> LatestAsync(int id, CancellationToken ct) => db.SignupSubmissions.AsNoTracking()
        .Where(s => s.ParticipantId == id && s.ConfirmedAt != null)
        .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
}

internal sealed class SignupCodeRecoveryWorker(IServiceScopeFactory scopes, IOptions<SignupConfirmationMailOptions> settings,
    IHostEnvironment environment, ILogger<SignupCodeRecoveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Value.AllowsDelivery(environment)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (!await scope.ServiceProvider.GetRequiredService<SignupCodeRecovery>().SendOneAsync(stoppingToken))
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch
            {
                logger.LogWarning("Signup code recovery worker will retry its queue check");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
