using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Modules.Participants.Persistence;
using Fastasys.Modules.Participants.Profile;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class ParticipantSignupAccessPostgresTests
{
    [PostgresFact]
    public async Task ReusableAccessIsStableAndRevocationCannotResurrectOldVerifier()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTime(2027, 2, 1, 12, 0, 0, DateTimeKind.Utc);
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        string version;
        const int id = 123;
        const int other = 124;
        await using (var seed = new ParticipantsDbContext(database.ParticipantsOptions))
        {
            var participant = new Participant { Id = id, Email = "shared@example.invalid", PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456") };
            seed.Participants.Add(participant);
            seed.Participants.Add(new Participant { Id = other, Email = participant.Email, PasswordHash = BCrypt.Net.BCrypt.HashPassword("234567") });
            await seed.SaveChangesAsync(ct);
            version = ParticipantCodeRecoverySecurity.Version(participant);
        }
        ParticipantSignupAccessData Candidate(string value) =>
            new(id, "1:1:2027", version, ParticipantCodeRecoverySecurity.TokenHash(value), "protected-" + value, now.AddDays(25));
        async Task<ParticipantSignupAccessData?> Issue(string value)
        {
            await using var owner = new ParticipantsDbContext(database.ParticipantsOptions);
            return await new ParticipantSignupAccessOperations(owner).GetOrCreateAsync(Candidate(value), now, false, null, ct);
        }

        var issued = await Task.WhenAll(Issue("first"), Issue("second"));
        Assert.NotNull(issued[0]);
        Assert.Equal(issued[0], issued[1]);
        var first = issued[0]!;
        await using (var owner = new ParticipantsDbContext(database.ParticipantsOptions))
        {
            var access = new ParticipantSignupAccessOperations(owner);
            Assert.Equal(first, await access.FindAsync(first.TokenHash, now, null, ct));
            Assert.Equal(first, await access.FindAsync(first.TokenHash, now.AddDays(2), null, ct));
            Assert.True(await access.IsCurrentAsync(id, first.TokenHash, version, first.ReleaseVersion, now, null, ct));
            Assert.False(await access.IsCurrentAsync(other, first.TokenHash, version, first.ReleaseVersion, now, null, ct));
            Assert.False(await access.IsCurrentAsync(id, first.TokenHash, version, "2:1:2027", now, null, ct));
            Assert.Null(await access.FindAsync(first.TokenHash, first.ExpiresAt, null, ct));
            Assert.True(await access.RevokeAsync(id, ct));
            Assert.Null(await access.FindAsync(first.TokenHash, now, null, ct));
            Assert.Null(await access.GetOrCreateAsync(Candidate("delayed-mail"), now, false, null, ct, allowReissue: false));
        }

        var replacement = await Issue("replacement");
        Assert.NotNull(replacement);
        Assert.NotEqual(first.TokenHash, replacement!.TokenHash);
        Assert.Equal(replacement, await Issue("fourth"));
        await using (var owner = new ParticipantsDbContext(database.ParticipantsOptions))
        {
            var access = new ParticipantSignupAccessOperations(owner);
            Assert.Null(await access.FindAsync(first.TokenHash, now, null, ct));
            var extended = Candidate("extended") with { ExpiresAt = now.AddDays(40) };
            Assert.Null(await access.GetOrCreateAsync(extended, replacement.ExpiresAt, false, null, ct, allowReissue: false));
            Assert.Null(await access.FindAsync(replacement.TokenHash, replacement.ExpiresAt, null, ct));
            var renewed = await access.GetOrCreateAsync(extended, replacement.ExpiresAt, false, null, ct);
            Assert.NotNull(renewed);
            Assert.NotEqual(replacement.TokenHash, renewed.TokenHash);
            Assert.Null(await access.FindAsync(replacement.TokenHash, replacement.ExpiresAt, null, ct));
            var participant = await owner.Participants.SingleAsync(p => p.Id == id, ct);
            participant.PasswordHash = BCrypt.Net.BCrypt.HashPassword("345678");
            await owner.SaveChangesAsync(ct);
            Assert.Null(await access.FindAsync(renewed!.TokenHash, now.AddDays(26), null, ct));
            owner.Participants.Remove(participant);
            await owner.SaveChangesAsync(ct);
        }
        await using var read = new ParticipantsDbContext(database.ParticipantsOptions);
        Assert.Empty(await read.SignupAccessLinks.ToListAsync(ct));
    }
}
