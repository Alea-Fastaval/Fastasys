using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.Modules.Participants.Profile;
using ParticipantsDbContext = Fastasys.Modules.Participants.Persistence.ParticipantsDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Tests;

public sealed class ParticipantCoreOwnershipPostgresTests
{
    private sealed record Actor(int? Id) : IAuditRequest
    {
        int? IAuditRequest.Actor => Id;
    }

    private sealed class ProfileFacts : IProfileValidationFacts
    {
        public Task<bool> HasAuditedPaymentsAsync(int participantId) => Task.FromResult(false);
        public Task<bool> IsActiveOrganizerAreaAsync(int organizerAreaId) => Task.FromResult(false);
        public Task<bool> IsKnownGameAsync(int activityId) => Task.FromResult(false);
    }

    [PostgresFact]
    public async Task AdoptionAndSharedCoreWritesPreserveProfileCredentialsBalanceAndAudit()
    {
        const string previousOwnership = "20261228192134_TransferParticipantDocumentsLookupsOwnership";
        const string previousModule = "20261228192137_AdoptExistingParticipantDocumentsLookups";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        var legacy = host.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var person = new Participant { Id = 42, FirstName = "Legacy", LastName = "Test", AmountPaid = 100, ActivityLanguages = [ParticipantLanguage.Danish, ParticipantLanguage.English] };
        host.Participants.Add(person);
        await host.SaveChangesAsync(ct);
        var identity = await Identity();

        var actor = new Actor(17);
        await using var owner = new ParticipantsDbContext(database.ParticipantsOptions, actor);
        var module = owner.GetService<IMigrator>();
        await module.MigrateAsync(previousModule, ct);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        Assert.False(host.Database.HasPendingModelChanges());
        Assert.Equal(identity, await Identity());

        var profile = new SaveParticipant(new ProfileStore(owner), new ProfileFacts());
        Assert.Equal(ProfileWriteOutcome.Saved, (await profile.UpdateFieldAsync(person.Id, "firstName", JsonSerializer.SerializeToElement("Changed"))).Outcome);
        Assert.Equal("Changed", (await host.Participants.AsNoTracking().SingleAsync(ct)).FirstName);
        Assert.Contains(await host.AuditEntries.AsNoTracking().ToListAsync(ct), row => row.TargetType == "participant" &&
            row.Action == "update" && row.ChangedFields != null && row.ChangedFields.Contains("firstName"));
        var writes = new ParticipantCoreWrites(owner, actor);
        var password = await writes.RenewPasswordAsync(person.Id, ct);
        Assert.NotNull(password);
        Assert.Matches("^[1-9][0-9]{5}$", password);
        Assert.NotEqual(password, (await host.Participants.AsNoTracking().SingleAsync(ct)).PasswordHash);

        var now = new DateTime(2027, 3, 25, 12, 0, 0, DateTimeKind.Utc);
        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            await writes.ApplyPaymentBalanceAsync(person.Id, 100, null, 25, now, transaction.GetDbTransaction(), ct);
            await writes.ConfirmSignupAsync(person.Id, new Dictionary<string, object?> { ["FirstName"] = "Signup", ["OriginalPrice"] = 200m },
                125, null, transaction.GetDbTransaction(), ct);
            Assert.Equal(125, (await host.Participants.AsNoTracking().SingleAsync(ct)).AmountPaid);
            Assert.Equal("Signup", (await host.Participants.AsNoTracking().SingleAsync(ct)).FirstName);
            await transaction.RollbackAsync(ct);
        }
        var restored = await host.Participants.AsNoTracking().SingleAsync(ct);
        Assert.Equal(100, restored.AmountPaid);
        Assert.Equal("Changed", restored.FirstName);
        Assert.Null(restored.OriginalPrice);
        Assert.DoesNotContain(await host.AuditEntries.AsNoTracking().ToListAsync(ct), row => row.TargetType == "participantPayment");

        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            var result = await writes.InsertSignupAsync(new Participant { FirstName = "New" }, now, transaction.GetDbTransaction(), ct);
            Assert.Equal(1, result.Id);
            Assert.NotEqual(result.Password, result.PasswordHash);
            Assert.Equal(2, await host.Participants.CountAsync(ct));
            await transaction.RollbackAsync(ct);
        }
        Assert.Single(await host.Participants.AsNoTracking().ToListAsync(ct));
        await module.MigrateAsync(previousModule, ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identity, await Identity());
        Assert.Equal(person.Id, (await host.Participants.AsNoTracking().SingleAsync(ct)).Id);

        Task<long> Identity() => host.Database.SqlQueryRaw<long>("""SELECT oid::bigint AS "Value" FROM pg_class WHERE relname = 'participants'""").SingleAsync(ct);
    }
}
