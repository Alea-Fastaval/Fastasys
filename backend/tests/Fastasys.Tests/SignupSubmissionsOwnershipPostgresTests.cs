using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Modules.Signup.Persistence;
using Fastasys.Modules.Signup.Submissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data.Common;

namespace Fastasys.Tests;

public sealed class SignupSubmissionsOwnershipPostgresTests
{
    [PostgresFact]
    public async Task ConfirmationAndHeldIntentCommitTogetherAndConcurrentPendingDeleteCannotDeleteTheConfirmedSignup()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        await using var owner = new SignupDbContext(database.SignupOptions);
        var store = new SignupSubmissionStore(owner);
        var participant = new Participant { Id = 42, FirstName = "Synthetic", LastName = "Signup" };
        host.Participants.Add(participant);
        await host.SaveChangesAsync(ct);
        var now = new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc);
        var token = new string('a', SignupSubmissionData.TokenLength);
        var id = await store.CreateAsync(new SignupSubmissionData { Token = token, Language = "da", CreatedAt = now }, ct);

        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            var submission = (await store.ReadLockedAsync(token, transaction.GetDbTransaction(), ct))!;
            submission.ConfirmedAt = now;
            submission.ParticipantId = participant.Id;
            await store.ConfirmAsync(submission, Intent(), transaction.GetDbTransaction(), ct);
            Assert.Single(await host.SignupConfirmationMailIntents.AsNoTracking().ToListAsync(ct));
            await transaction.RollbackAsync(ct);
        }
        Assert.Null((await host.SignupSubmissions.AsNoTracking().SingleAsync(ct)).ConfirmedAt);
        Assert.Empty(await host.SignupConfirmationMailIntents.AsNoTracking().ToListAsync(ct));

        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            var held = (await store.ReadLockedAsync(token, transaction.GetDbTransaction(), ct))!;
            var signal = new DeleteAttempt();
            await using var concurrent = new SignupDbContext(new DbContextOptionsBuilder<SignupDbContext>(database.SignupOptions)
                .AddInterceptors(signal).Options);
            var deletion = new SignupSubmissionStore(concurrent).DeletePendingAsync(id, ct);
            await signal.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.False(deletion.IsCompleted);
            held.ConfirmedAt = now;
            held.ParticipantId = participant.Id;
            await store.ConfirmAsync(held, Intent(), transaction.GetDbTransaction(), ct);
            await transaction.CommitAsync(ct);
            Assert.Equal(0, await deletion.WaitAsync(TimeSpan.FromSeconds(10), ct));
        }

        Assert.Equal(now, (await host.SignupSubmissions.AsNoTracking().SingleAsync(ct)).ConfirmedAt);
        var saved = await host.SignupConfirmationMailIntents.AsNoTracking().SingleAsync(ct);
        Assert.Equal(SignupConfirmationMailState.HeldForReview, saved.State);
        Assert.Equal(id, saved.SignupSubmissionId);
        Assert.Empty(await store.ListPendingAsync(ct));

        SignupConfirmationMailIntentData Intent() => new()
        {
            SignupSubmissionId = id,
            TemplateKey = "signup-confirmation",
            Language = "da",
            Kind = SignupConfirmationMailKind.NewSignup,
            RecordedAt = now,
        };
    }

    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveExistingSubmissionAndHeldIntentTables()
    {
        const string previousLegacy = "20261228195642_TransferSignupFormSettingsOwnership";
        const string previousSignup = "20261228195644_AdoptExistingSignupFormSettings";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        var legacy = host.GetService<IMigrator>();
        await legacy.MigrateAsync(previousLegacy, ct);
        var timestamp = new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc);
        // The historical schema intentionally does not have the new review-context column.
        var token = new string('b', SignupSubmissionData.TokenLength);
        await host.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO signup_submissions ("Token", "Language", "Data", "CreatedAt", "ConfirmedAt")
            VALUES ({token}, 'en', {"{}"}::json, {timestamp}, {timestamp})
            """, ct);
        var rowId = await host.Database.SqlQuery<int>($"""
            SELECT "Id" AS "Value" FROM signup_submissions WHERE "Token" = {token}
            """).SingleAsync(ct);
        host.SignupConfirmationMailIntents.Add(new SignupConfirmationMailIntent
        {
            SignupSubmissionId = rowId,
            TemplateKey = "signup-confirmation",
            Language = "en",
            RecordedAt = timestamp,
        });
        await host.SaveChangesAsync(ct);
        var identities = await Identities();

        await using var owner = new SignupDbContext(database.SignupOptions);
        var module = owner.GetService<IMigrator>();
        await module.MigrateAsync(previousSignup, ct);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(rowId, (await owner.Submissions.AsNoTracking().SingleAsync(ct)).Id);
        Assert.Equal(rowId, (await owner.MailIntents.AsNoTracking().SingleAsync(ct)).SignupSubmissionId);
        await module.MigrateAsync(previousSignup, ct);
        await legacy.MigrateAsync(previousLegacy, ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(rowId, await host.Database.SqlQueryRaw<int>("SELECT \"Id\" AS \"Value\" FROM signup_submissions").SingleAsync(ct));
        Assert.Equal(rowId, (await host.SignupConfirmationMailIntents.AsNoTracking().SingleAsync(ct)).SignupSubmissionId);

        Task<List<long>> Identities() => host.Database.SqlQueryRaw<long>("""
            SELECT oid::bigint AS "Value" FROM pg_class
            WHERE relname IN ('signup_submissions', 'signup_confirmation_mail_intents')
            ORDER BY relname
            """).ToListAsync(ct);
    }

    private sealed class DeleteAttempt : DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("DELETE FROM signup_submissions", StringComparison.Ordinal)) Started.TrySetResult();
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
