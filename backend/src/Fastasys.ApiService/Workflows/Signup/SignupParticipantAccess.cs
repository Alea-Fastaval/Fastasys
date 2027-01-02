using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.ReadProjections.Signup;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Workflows.Signup;

// The bookmark is a reusable bearer credential. A distinct short-lived capability
// is held only in the signup UI's memory (not ambient cookies or browser storage).
public sealed class SignupParticipantAccess(FastasysDbContext db, IParticipantSignupAccess owner,
    SignupStatusReader status, IDataProtectionProvider protection, TimeProvider clock, IHostEnvironment environment, ILogger<SignupParticipantAccess> logger)
{
    public sealed record Session(int ParticipantId, string CredentialVersion, string ReleaseVersion, string LinkHash, DateTime ExpiresAt);
    private sealed record Release(string Version, DateTime ExpiresAt);
    private IDataProtector SessionProtector => protection.CreateProtector("Fastasys.Signup.AccessSession.v1",
        environment.ApplicationName, environment.EnvironmentName);
    private IDataProtector LinkProtector(int participantId) => protection.CreateProtector("Fastasys.Signup.Bookmark.v1",
        environment.ApplicationName, environment.EnvironmentName, participantId.ToString(CultureInfo.InvariantCulture));

    public async Task<string?> IssueAsync(int participantId, string credentialVersion, CancellationToken ct, int? expectedSubmissionId = null)
    {
        try { return await IssueCoreAsync(participantId, credentialVersion, ct, expectedSubmissionId); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            // Access-link generation is not allowed to turn a committed confirmation into a failure.
            logger.LogWarning("A registration access link could not be issued");
            return null;
        }
    }

    private async Task<string?> IssueCoreAsync(int participantId, string credentialVersion, CancellationToken ct, int? expectedSubmissionId)
    {
        if (!db.Database.IsNpgsql()) return null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await SignupReleaseLock.SharedAsync(db, ct);
        if (await CurrentReleaseAsync(ct) is not { } release || !await LockParticipantAsync(participantId, ct)) return null;
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId, ct);
        var submission = await LatestAsync(participantId, ct);
        if (participant is null || submission is null || (expectedSubmissionId is not null && submission.Id != expectedSubmissionId)
            || SignupRecipientFacts.AuthorizedRecipient(participant, submission) is null
            || !ParticipantCodeRecoverySecurity.Eligible(participant)
            || !ParticipantCodeRecoverySecurity.Equal(credentialVersion, ParticipantCodeRecoverySecurity.Version(participant))) return null;

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var candidate = new ParticipantSignupAccessData(participantId, release.Version, credentialVersion,
            ParticipantCodeRecoverySecurity.TokenHash(token), LinkProtector(participantId).Protect(token), release.ExpiresAt);
        var current = await owner.GetOrCreateAsync(candidate, clock.GetUtcNow().UtcDateTime, false, tx.GetDbTransaction(), ct, allowReissue: expectedSubmissionId is null);
        if (current is null) return null;
        // An unavailable or incorrect key may not replace an existing valid bookmark silently.
        string raw;
        try { raw = LinkProtector(participantId).Unprotect(current.ProtectedToken); }
        catch (CryptographicException) { return null; }
        if (!IsToken(raw) || !ParticipantCodeRecoverySecurity.Equal(current.TokenHash, ParticipantCodeRecoverySecurity.TokenHash(raw))) return null;
        await tx.CommitAsync(ct);
        return "/signup#access=" + raw;
    }

    public async Task<string?> RedeemAsync(string? token, CancellationToken ct)
    {
        if (!IsToken(token) || !db.Database.IsNpgsql()) return null;
        var hash = ParticipantCodeRecoverySecurity.TokenHash(token!);
        if (await owner.FindAsync(hash, clock.GetUtcNow().UtcDateTime, null, ct) is not { } target) return null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await SignupReleaseLock.SharedAsync(db, ct);
        if (await CurrentReleaseAsync(ct) is not { } release || !await LockParticipantAsync(target.ParticipantId, ct)) return null;
        var session = new Session(target.ParticipantId, target.CredentialVersion, target.ReleaseVersion, hash,
            new[] { target.ExpiresAt, release.ExpiresAt, clock.GetUtcNow().UtcDateTime.AddMinutes(30) }.Min());
        if (!await IsCurrentAsync(session, tx.GetDbTransaction(), ct)) return null;
        var capability = SessionProtector.Protect(JsonSerializer.Serialize(session));
        await tx.CommitAsync(ct);
        return capability;
    }

    public async Task<Session?> ValidateAsync(string? capability, int? expectedParticipant, DbTransaction? transaction, CancellationToken ct)
    {
        if (capability is not { Length: > 0 and <= 2048 }) return null;
        Session? session;
        try { session = JsonSerializer.Deserialize<Session>(SessionProtector.Unprotect(capability)); }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException) { return null; }
        return session is { ParticipantId: > 0 }
            && (expectedParticipant is null || expectedParticipant == session.ParticipantId)
            && await IsCurrentAsync(session, transaction, ct) ? session : null;
    }

    private async Task<bool> IsCurrentAsync(Session session, DbTransaction? transaction, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (session.ExpiresAt <= now || await CurrentReleaseAsync(ct) is not { } release
            || !ParticipantCodeRecoverySecurity.Equal(release.Version, session.ReleaseVersion)) return false;
        if (!await owner.IsCurrentAsync(session.ParticipantId, session.LinkHash, session.CredentialVersion,
                session.ReleaseVersion, now, transaction, ct)) return false;
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == session.ParticipantId, ct);
        var submission = await LatestAsync(session.ParticipantId, ct);
        return participant is not null && submission is not null && SignupRecipientFacts.AuthorizedRecipient(participant, submission) is not null;
    }

    private async Task<Release?> CurrentReleaseAsync(CancellationToken ct)
    {
        var current = await status.ReadAsync(ct);
        if (!current.PublicSignupReleased || !current.IsSignupOpen || current.IsLateSignup || current.SignupEnd is not { } end
            || end == DateOnly.MaxValue) return null;
        var expiresAt = ConventionTime.CopenhagenToUtc(end.AddDays(1).ToDateTime(TimeOnly.MinValue));
        if (expiresAt <= clock.GetUtcNow().UtcDateTime) return null;
        var module = await db.SignupConfigModules.AsNoTracking().SingleOrDefaultAsync(m => m.Key == SignupPublicRelease.Key, ct);
        var release = SignupPublicRelease.Read(module?.Revision ?? 0, module?.Definition);
        var settings = await db.SignupSettings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == SignupSettings.SingletonId, ct);
        return release.AppliesTo(settings?.DatesRevision ?? 0, current.ConventionStart?.Year)
            ? new(FormattableString.Invariant($"{release.Revision}:{release.DatesRevision}:{release.Year}"), expiresAt) : null;
    }

    private async Task<bool> LockParticipantAsync(int id, CancellationToken ct) =>
        (await db.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM participants WHERE "Id" = {id} FOR UPDATE""").ToListAsync(ct)).Count == 1;

    private Task<SignupSubmission?> LatestAsync(int id, CancellationToken ct) => db.SignupSubmissions.AsNoTracking()
        .Where(s => s.ParticipantId == id && s.ConfirmedAt != null)
        .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);

    private static bool IsToken(string? token) => token is { Length: 64 } && token.All(Uri.IsHexDigit);
}
