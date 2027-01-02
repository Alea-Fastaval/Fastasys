using System.Data.Common;
using System.Globalization;
using AuditEntry = Fastasys.ApiService.Data.Entities.AuditEntry;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Modules.Participants.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Participants.Profile;

internal sealed class ParticipantSignupAccessOperations(ParticipantsDbContext db) : IParticipantSignupAccess
{
    public async Task<ParticipantSignupAccessData?> GetOrCreateAsync(ParticipantSignupAccessData candidate, DateTime now,
        bool replace, DbTransaction? transaction, CancellationToken ct, bool allowReissue = true)
    {
        if (candidate.ExpiresAt <= now) return null;
        if (transaction is not null)
        {
            await using var shared = await ModuleDbContexts.EnlistPostgresAsync<ParticipantsDbContext>(transaction, options => new(options), ct);
            return await WriteAsync(shared, candidate, now, replace, ct, allowReissue);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var result = await WriteAsync(db, candidate, now, replace, ct, allowReissue);
        if (result is not null) await tx.CommitAsync(ct);
        return result;
    }

    private static async Task<ParticipantSignupAccessData?> WriteAsync(ParticipantsDbContext context,
        ParticipantSignupAccessData candidate, DateTime now, bool replace, CancellationToken ct, bool allowReissue)
    {
        // Serialize issuance/revocation with all participant mutations, including credential reset.
        var participant = (await context.Participants.FromSqlInterpolated(
            $"SELECT * FROM participants WHERE \"Id\" = {candidate.ParticipantId} FOR UPDATE").AsNoTracking().ToListAsync(ct)).SingleOrDefault();
        if (participant is null || !ParticipantCodeRecoverySecurity.Eligible(participant)
            || !ParticipantCodeRecoverySecurity.Equal(ParticipantCodeRecoverySecurity.Version(participant), candidate.CredentialVersion))
            return null;

        var row = await context.SignupAccessLinks.SingleOrDefaultAsync(r => r.ParticipantId == candidate.ParticipantId, ct);
        if (!replace && row is not null && Matches(row, candidate.CredentialVersion, candidate.ReleaseVersion, now))
            return ToData(row);
        if (row is not null && !allowReissue) return null;
        if (row is null)
        {
            row = new ParticipantSignupAccess { ParticipantId = candidate.ParticipantId };
            context.SignupAccessLinks.Add(row);
        }
        row.CredentialVersion = candidate.CredentialVersion;
        row.ReleaseVersion = candidate.ReleaseVersion;
        row.TokenHash = candidate.TokenHash;
        row.ProtectedToken = candidate.ProtectedToken;
        row.ExpiresAt = candidate.ExpiresAt;
        row.RevokedAt = null;
        await context.SaveChangesAsync(ct);
        return ToData(row);
    }

    public async Task<ParticipantSignupAccessData?> FindAsync(string tokenHash, DateTime now, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) return await FindCoreAsync(db, tokenHash, now, ct);
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<ParticipantsDbContext>(transaction, options => new(options), ct);
        return await FindCoreAsync(shared, tokenHash, now, ct);
    }

    private static async Task<ParticipantSignupAccessData?> FindCoreAsync(ParticipantsDbContext context, string tokenHash, DateTime now, CancellationToken ct)
    {
        var row = await context.SignupAccessLinks.AsNoTracking().SingleOrDefaultAsync(r => r.TokenHash == tokenHash && r.RevokedAt == null && r.ProtectedToken != null && r.ExpiresAt > now, ct);
        if (row is null) return null;
        var participant = await context.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == row.ParticipantId, ct);
        return participant is not null && ParticipantCodeRecoverySecurity.Eligible(participant)
            && ParticipantCodeRecoverySecurity.Equal(row.CredentialVersion, ParticipantCodeRecoverySecurity.Version(participant))
            ? ToData(row) : null;
    }

    public async Task<bool> IsCurrentAsync(int participantId, string tokenHash, string credentialVersion, string releaseVersion,
        DateTime now, DbTransaction? transaction, CancellationToken ct)
    {
        var row = await FindAsync(tokenHash, now, transaction, ct);
        return row is not null && row.ParticipantId == participantId
            && ParticipantCodeRecoverySecurity.Equal(row.CredentialVersion, credentialVersion)
            && ParticipantCodeRecoverySecurity.Equal(row.ReleaseVersion, releaseVersion);
    }

    public async Task<bool> RevokeAsync(int participantId, CancellationToken ct, int? actorId = null, DateTime? now = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var participant = (await db.Participants.FromSqlInterpolated(
            $"SELECT * FROM participants WHERE \"Id\" = {participantId} FOR UPDATE").AsNoTracking().ToListAsync(ct)).SingleOrDefault();
        if (participant is null) return false;
        var row = await db.SignupAccessLinks.SingleOrDefaultAsync(r => r.ParticipantId == participantId, ct);
        if (row is null)
        {
            row = new ParticipantSignupAccess { ParticipantId = participantId, ExpiresAt = now ?? DateTime.UtcNow };
            db.SignupAccessLinks.Add(row);
        }
        row.TokenHash = null;
        row.ProtectedToken = null;
        row.RevokedAt = now ?? DateTime.UtcNow;
        if (actorId is int actor)
        {
            db.Set<AuditEntry>().Add(new AuditEntry
            {
                ActorUserId = actor,
                OccurredAtUtc = now ?? DateTime.UtcNow,
                TargetType = "Participant",
                TargetId = participantId.ToString(CultureInfo.InvariantCulture),
                Action = "revoke",
                ChangedFields = ["SignupAccessLink"],
            });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static bool Matches(ParticipantSignupAccess row, string credentialVersion, string releaseVersion, DateTime now) =>
        row.ExpiresAt > now && row.RevokedAt == null && row.TokenHash is not null && row.ProtectedToken is not null
        && ParticipantCodeRecoverySecurity.Equal(row.CredentialVersion, credentialVersion)
        && ParticipantCodeRecoverySecurity.Equal(row.ReleaseVersion, releaseVersion);

    private static ParticipantSignupAccessData ToData(ParticipantSignupAccess row) =>
        new(row.ParticipantId, row.ReleaseVersion, row.CredentialVersion, row.TokenHash!, row.ProtectedToken!, row.ExpiresAt);
}
