using Fastasys.ApiService.Contracts;
using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Modules.Participants.Profile;
using ParticipantsDbContext = Fastasys.Modules.Participants.Persistence.ParticipantsDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Actual PostgreSQL call sites execute the owner and carry the direct test's database interceptors.
// Fast synthetic workflow tests keep their in-memory unit of work.
internal sealed class ParticipantCoreTestServices(FastasysDbContext host) : IParticipantCoreWrites, IParticipantSignupWrites
{
    internal static void Register(IServiceCollection services)
    {
        services.AddScoped<IParticipantCoreWrites, ParticipantCoreTestServices>();
        services.AddScoped<IParticipantSignupWrites, ParticipantCoreTestServices>();
    }

    private ParticipantsDbContext Open()
    {
        var builder = new DbContextOptionsBuilder<ParticipantsDbContext>().UseNpgsql(host.Database.GetConnectionString());
        var interceptors = host.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.Interceptors;
        if (interceptors is not null) builder.AddInterceptors(interceptors);
        return new ParticipantsDbContext(builder.Options);
    }

    private async Task<T> Actual<T>(Func<ParticipantCoreWrites, Task<T>> action)
    {
        await using var db = Open();
        return await action(new ParticipantCoreWrites(db));
    }

    private async Task Actual(Func<ParticipantCoreWrites, Task> action)
    {
        await using var db = Open();
        await action(new ParticipantCoreWrites(db));
    }

    public async Task<string?> RenewPasswordAsync(int id, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return await Actual(writes => writes.RenewPasswordAsync(id, ct));
        var row = await host.Participants.FindAsync([id], ct);
        if (row is null) return null;
        var password = ParticipantPasswords.Renew(row);
        row.UpdatedAt = DateTime.UtcNow;
        await host.SaveChangesAsync(ct);
        return password;
    }

    public async Task<ParticipantArrivalWriteOutcome> ApplyArrivalAsync(ParticipantArrivalMutation mutation, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return await Actual(writes => writes.ApplyArrivalAsync(mutation, ct));
        var row = await host.Participants.FindAsync([mutation.ParticipantId], ct);
        var refusal = ParticipantArrivalRules.Refusal(row, mutation);
        if (refusal != ParticipantArrivalWriteOutcome.Saved) return refusal;
        ParticipantArrivalRules.Apply(row!, mutation);
        await host.SaveChangesAsync(ct);
        return ParticipantArrivalWriteOutcome.Saved;
    }

    public Task ApplyPaymentBalanceAsync(int id, int expectedAmountPaid, DateTime? expectedCheckedInAt, int delta,
        DateTime now, DbTransaction transaction, CancellationToken ct)
        => Actual(writes => writes.ApplyPaymentBalanceAsync(id, expectedAmountPaid, expectedCheckedInAt, delta, now, transaction, ct));

    public async Task<ParticipantInsertResult> InsertSignupAsync(ParticipantProfileData input, DateTime now, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return await Actual(writes => writes.InsertSignupAsync(input, now, transaction, ct));
        var participant = (Participant)input;
        var password = ParticipantPasswords.Renew(participant);
        participant.CreatedAt = now;
        participant.Id = ParticipantRules.LowestFreeId(await host.Participants.Select(row => row.Id).ToListAsync(ct));
        host.Participants.Add(participant);
        await host.SaveChangesAsync(ct);
        return new(participant.Id, password, participant.PasswordHash!);
    }

    public async Task ConfirmSignupAsync(int id, IReadOnlyDictionary<string, object?> fields, int expectedAmountPaid,
        DateTime? expectedCheckedInAt, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) await Actual(writes => writes.ConfirmSignupAsync(id, fields, expectedAmountPaid, expectedCheckedInAt, transaction, ct));
        else await host.SaveChangesAsync(ct);
    }

    public async Task RemoveAsync(int id, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) await Actual(writes => writes.RemoveAsync(id, transaction, ct));
        else host.Participants.Remove((await host.Participants.FindAsync([id], ct))!);
    }

    public async Task ClearAsync(DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) await Actual(writes => writes.ClearAsync(transaction, ct));
        else host.Participants.RemoveRange(host.Participants);
    }

    public async Task<ParticipantSignupIdentity> VerifyIdAsync(int? id, string? password, DateTime now, CancellationToken ct)
    {
        if (host.Database.IsRelational())
        {
            await using var db = Open();
            return await new Fastasys.ApiService.Modules.Participants.Profile.ParticipantSignupWrites(db).VerifyIdAsync(id, password, now, ct);
        }
        var rows = id is int participantId ? await host.Participants.Where(p => p.Id == participantId).ToListAsync(ct) : [];
        return await Verify(rows, password, now, ct);
    }

    public async Task<ParticipantSignupIdentity> VerifyIdentifierAsync(string identifier, string? password, DateTime now, CancellationToken ct)
    {
        if (host.Database.IsRelational())
        {
            await using var db = Open();
            return await new Fastasys.ApiService.Modules.Participants.Profile.ParticipantSignupWrites(db).VerifyIdentifierAsync(identifier, password, now, ct);
        }
        var rows = int.TryParse(identifier, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? await host.Participants.Where(p => p.Id == number).ToListAsync(ct)
            : await host.Participants.Where(p => p.Email.ToLower() == identifier.ToLowerInvariant()).OrderBy(p => p.Id).ToListAsync(ct);
        return await Verify(rows, password, now, ct);
    }

    private async Task<ParticipantSignupIdentity> Verify(List<Participant> rows, string? password, DateTime now, CancellationToken ct)
    {
        var (check, found) = ParticipantPasswords.Verify(rows, password, now);
        await host.SaveChangesAsync(ct);
        return found is not null ? new(ParticipantSignupAuthentication.Verified, found.Id) { CredentialVersion = ParticipantCodeRecoverySecurity.Version(found) }
            : new(check == ParticipantPasswords.Check.Locked ? ParticipantSignupAuthentication.Locked : ParticipantSignupAuthentication.Wrong);
    }
}
