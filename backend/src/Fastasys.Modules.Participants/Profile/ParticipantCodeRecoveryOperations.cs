using System.Data.Common;
using Fastasys.Persistence;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Modules.Participants.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Participants.Profile;

internal sealed class ParticipantCodeRecoveryOperations(ParticipantsDbContext db) : IParticipantCodeRecovery
{
    public async Task QueueAsync(int participantId, int submissionId, string releaseVersion, string recipient, string credentialVersion, string tokenHash, string protectedSnapshot, DateTime now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var participant = await LockParticipantAsync(participantId, ct);
        if (participant is null || !ParticipantCodeRecoverySecurity.Eligible(participant)
            || !ParticipantCodeRecoverySecurity.Equal(participant.Email.Trim(), recipient)
            || !ParticipantCodeRecoverySecurity.Equal(ParticipantCodeRecoverySecurity.Version(participant), credentialVersion)) return;
        var challenge = await db.CodeRecoveries.SingleOrDefaultAsync(row => row.ParticipantId == participantId, ct);
        // No repeated messages or invalidation of an outstanding link, even when requested from many IPs.
        if (challenge?.ExpiresAt > now) return;
        if (challenge is null)
        {
            challenge = new ParticipantCodeRecovery { ParticipantId = participantId };
            db.CodeRecoveries.Add(challenge);
        }
        challenge.SubmissionId = submissionId;
        challenge.ReleaseVersion = releaseVersion;
        challenge.TokenHash = tokenHash;
        challenge.CredentialVersion = credentialVersion;
        challenge.ExpiresAt = now + ParticipantCodeRecoverySecurity.Lifetime;
        challenge.ProtectedSnapshot = protectedSnapshot;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<ParticipantCodeRecoveryLease?> ClaimAsync(DateTime now, CancellationToken ct)
    {
        await db.CodeRecoveries.Where(row => row.ExpiresAt <= now && (row.ProtectedSnapshot != null || row.TokenHash != null))
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ProtectedSnapshot, (string?)null)
                .SetProperty(row => row.TokenHash, (string?)null).SetProperty(row => row.CredentialVersion, (string?)null), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var candidates = await db.CodeRecoveries.FromSqlInterpolated($"""
            SELECT * FROM participant_code_recoveries
            WHERE "ProtectedSnapshot" IS NOT NULL AND "TokenHash" IS NOT NULL AND "ExpiresAt" > {now}
            ORDER BY "ExpiresAt", "ParticipantId" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).AsNoTracking().ToListAsync(ct);
        if (candidates.SingleOrDefault() is not { } challenge) return null;
        // A crash after claiming must never cause a duplicate send. Retain the verifier only until expiry.
        await db.CodeRecoveries.Where(row => row.ParticipantId == challenge.ParticipantId && row.TokenHash == challenge.TokenHash)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ProtectedSnapshot, (string?)null), ct);
        await tx.CommitAsync(ct);
        return new(challenge.ParticipantId, challenge.SubmissionId, challenge.ReleaseVersion, challenge.TokenHash!, challenge.ExpiresAt, challenge.ProtectedSnapshot!);
    }

    public async Task<bool> IsCurrentAsync(ParticipantCodeRecoveryLease lease, DateTime now, CancellationToken ct)
    {
        var challenge = await db.CodeRecoveries.AsNoTracking().SingleOrDefaultAsync(row => row.ParticipantId == lease.ParticipantId
            && row.SubmissionId == lease.SubmissionId && row.ReleaseVersion == lease.ReleaseVersion && row.TokenHash == lease.TokenHash && row.ExpiresAt > now, ct);
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(row => row.Id == lease.ParticipantId, ct);
        return challenge?.CredentialVersion is { } version && participant is not null && ParticipantCodeRecoverySecurity.Eligible(participant)
            && ParticipantCodeRecoverySecurity.Equal(version, ParticipantCodeRecoverySecurity.Version(participant));
    }

    // Called only if delivery cannot safely be attempted. If SMTP may have accepted the message,
    // the verifier remains valid until expiry: a recipient may legitimately have received the link.
    public Task InvalidateAsync(ParticipantCodeRecoveryLease lease, CancellationToken ct) =>
        db.CodeRecoveries.Where(row => row.ParticipantId == lease.ParticipantId && row.TokenHash == lease.TokenHash)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.TokenHash, (string?)null)
                .SetProperty(row => row.CredentialVersion, (string?)null), ct);

    public Task<ParticipantCodeRecoveryTarget?> FindAsync(string tokenHash, DateTime now, CancellationToken ct) =>
        db.CodeRecoveries.AsNoTracking().Where(row => row.TokenHash == tokenHash && row.ExpiresAt > now)
            .Select(row => new ParticipantCodeRecoveryTarget(row.ParticipantId, row.SubmissionId, row.ReleaseVersion)).SingleOrDefaultAsync(ct);

    public async Task<ParticipantCodeRecoveryResult?> RedeemAsync(ParticipantCodeRecoveryTarget target, string tokenHash, DateTime now, DbTransaction transaction, CancellationToken ct)
    {
        // The workflow holds the participant row lock and validates the latest signup revision
        // inside this same transaction. Enlist the participant owner rather than opening a second transaction.
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<ParticipantsDbContext>(transaction, options => new(options), ct);
        var participant = await shared.Participants.SingleOrDefaultAsync(row => row.Id == target.ParticipantId, ct);
        var challenge = await shared.CodeRecoveries.SingleOrDefaultAsync(row => row.ParticipantId == target.ParticipantId, ct);
        if (participant is null || challenge?.TokenHash != tokenHash || challenge.SubmissionId != target.SubmissionId || challenge.ReleaseVersion != target.ReleaseVersion || challenge.ExpiresAt <= now
            || challenge.CredentialVersion is not { } version || !ParticipantCodeRecoverySecurity.Eligible(participant)
            || !ParticipantCodeRecoverySecurity.Equal(version, ParticipantCodeRecoverySecurity.Version(participant))) return null;

        var oldHash = participant.PasswordHash!;
        string code;
        do { code = ParticipantPasswords.Renew(participant); }
        while (BCrypt.Net.BCrypt.Verify(code, oldHash));
        challenge.TokenHash = null;
        challenge.CredentialVersion = null;
        challenge.ProtectedSnapshot = null;
        await shared.SaveChangesAsync(ct);
        return new(participant.Id, code);
    }

    private async Task<Participant?> LockParticipantAsync(int id, CancellationToken ct) =>
        (await db.Participants.FromSqlInterpolated($"SELECT * FROM participants WHERE \"Id\" = {id} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
}
