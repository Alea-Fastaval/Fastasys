using Fastasys.ApiService.Modules.Payments.Contracts;
using System.Data.Common;
using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class CheckInLivePostgresTests
{
    [PostgresFact]
    public async Task CommittedSettlementInvalidatesButConflictingSettlementDoesNot()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(ct);
        var participant = new Participant { FirstName = "Synthetic", AmountPaid = 100 };
        db.ParticipantTickets.Add(new ParticipantTicket
        {
            Participant = participant,
            TicketType = new TicketType { Name = "Synthetic entrance", Kind = TicketKind.Entrance, IsAllConvention = true, Price = 450 },
        });
        await db.SaveChangesAsync(ct);

        // Both independently tracked requests have the same original outstanding balance. The second
        // keeps its stale tracked participant when the controller loads that ID.
        await using var first = new FastasysDbContext(database.Options);
        await using var second = new FastasysDbContext(database.Options);
        _ = await first.Participants.SingleAsync(p => p.Id == participant.Id, ct);
        _ = await second.Participants.SingleAsync(p => p.Id == participant.Id, ct);
        var firstPublisher = new CheckInChangeSpy(async () =>
        {
            // A new connection can already observe the committed data when the hint is published.
            await using var read = new FastasysDbContext(database.Options);
            var committed = await read.Participants.SingleAsync(p => p.Id == participant.Id, ct);
            Assert.NotNull(committed.CheckedInAt);
            Assert.Equal(450, committed.AmountPaid);
        });
        var secondPublisher = new CheckInChangeSpy();
        var options = Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) });
        var firstController = new CheckInController(
            new RecordArrival(first, options, TimeProvider.System, ParticipantModuleTestServices.Resolve<IArrivalFacts>(first), ParticipantModuleTestServices.Resolve<IParticipantPaymentWrites>(first), firstPublisher),
            NullLogger<CheckInController>.Instance);
        var secondController = new CheckInController(
            new RecordArrival(second, options, TimeProvider.System, ParticipantModuleTestServices.Resolve<IArrivalFacts>(second), ParticipantModuleTestServices.Resolve<IParticipantPaymentWrites>(second), secondPublisher),
            NullLogger<CheckInController>.Instance);
        Assert.IsType<OkObjectResult>((await firstController.CheckInParticipant(participant.Id, new(), ct)).Result);
        Assert.IsType<ConflictObjectResult>((await secondController.CheckInParticipant(participant.Id, new(), ct)).Result);
        Assert.Equal(1, firstPublisher.Notifications);
        Assert.Equal(0, secondPublisher.Notifications);
        db.ChangeTracker.Clear();
        var saved = await db.Participants.SingleAsync(p => p.Id == participant.Id, ct);
        Assert.Equal(450, saved.AmountPaid);
        Assert.Equal(350, saved.CheckInBalance);
    }

    [PostgresFact]
    public async Task OnlyOneConcurrentFullyPaidCheckInCanCommitAndNotify()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(ct);
        var participant = new Participant { FirstName = "Fully paid", AmountPaid = 450 };
        db.ParticipantTickets.Add(new ParticipantTicket
        {
            Participant = participant,
            TicketType = new TicketType { Name = "Synthetic entrance", Kind = TicketKind.Entrance, IsAllConvention = true, Price = 450 },
        });
        await db.SaveChangesAsync(ct);
        var barrier = new WaitForBothUpdates();
        var concurrent = new DbContextOptionsBuilder<FastasysDbContext>(database.Options).AddInterceptors(barrier).Options;
        await using var first = new FastasysDbContext(concurrent);
        await using var second = new FastasysDbContext(concurrent);
        var firstTime = new DateTimeOffset(2027, 3, 24, 9, 0, 0, TimeSpan.Zero);
        var secondTime = firstTime.AddMinutes(1);
        var firstPublisher = new CheckInChangeSpy();
        var secondPublisher = new CheckInChangeSpy();
        var options = Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) });
        var firstController = new CheckInController(
            new RecordArrival(first, options, new TestClock(firstTime), ParticipantModuleTestServices.Resolve<IArrivalFacts>(first), ParticipantModuleTestServices.Resolve<IParticipantPaymentWrites>(first), firstPublisher),
            NullLogger<CheckInController>.Instance);
        var secondController = new CheckInController(
            new RecordArrival(second, options, new TestClock(secondTime), ParticipantModuleTestServices.Resolve<IArrivalFacts>(second), ParticipantModuleTestServices.Resolve<IParticipantPaymentWrites>(second), secondPublisher),
            NullLogger<CheckInController>.Instance);
        var results = await Task.WhenAll(firstController.CheckInParticipant(participant.Id, new(), ct), secondController.CheckInParticipant(participant.Id, new(), ct));

        // The interceptor forces both requests to read the same unchecked, already paid state before either UPDATE.
        Assert.Single(results, result => result.Result is OkObjectResult);
        var loser = Assert.IsType<ConflictObjectResult>(Assert.Single(results, result => result.Result is not OkObjectResult).Result);
        Assert.Equal("alreadyCheckedIn", loser.Value!.GetType().GetProperty("reason")!.GetValue(loser.Value));
        Assert.Equal(results[0].Result is OkObjectResult ? 1 : 0, firstPublisher.Notifications);
        Assert.Equal(results[1].Result is OkObjectResult ? 1 : 0, secondPublisher.Notifications);
        db.ChangeTracker.Clear();
        var saved = await db.Participants.SingleAsync(p => p.Id == participant.Id, ct);
        Assert.Equal(results[0].Result is OkObjectResult ? firstTime.UtcDateTime : secondTime.UtcDateTime, saved.CheckedInAt);
        Assert.Equal(450, saved.AmountPaid);
        Assert.Equal(0, saved.CheckInBalance);

        // A later desk can undo then check in again. An earlier loaded undo must not clear the new timestamp.
        await using var oldUndo = new FastasysDbContext(database.Options);
        _ = await oldUndo.Participants.SingleAsync(p => p.Id == participant.Id, ct);
        var thirdTime = secondTime.AddMinutes(1);
        var nextPublisher = new CheckInChangeSpy();
        var nextController = new CheckInController(
            new RecordArrival(db, options, new TestClock(thirdTime), ParticipantModuleTestServices.Resolve<IArrivalFacts>(db), ParticipantModuleTestServices.Resolve<IParticipantPaymentWrites>(db), nextPublisher),
            NullLogger<CheckInController>.Instance);
        var oldPublisher = new CheckInChangeSpy();
        var oldController = new CheckInController(
            new RecordArrival(oldUndo, options, new TestClock(thirdTime), ParticipantModuleTestServices.Resolve<IArrivalFacts>(oldUndo), ParticipantModuleTestServices.Resolve<IParticipantPaymentWrites>(oldUndo), oldPublisher),
            NullLogger<CheckInController>.Instance);
        Assert.IsType<OkObjectResult>((await nextController.Undo(new(participant.Id.ToString()), ct)).Result);
        Assert.IsType<OkObjectResult>((await nextController.CheckInParticipant(participant.Id, new(), ct)).Result);
        var outdatedUndo = Assert.IsType<ConflictObjectResult>((await oldController.Undo(new(participant.Id.ToString()), ct)).Result);
        Assert.Equal("checkInChanged", outdatedUndo.Value!.GetType().GetProperty("reason")!.GetValue(outdatedUndo.Value));
        Assert.Equal(2, nextPublisher.Notifications);
        Assert.Equal(0, oldPublisher.Notifications);
        db.ChangeTracker.Clear();
        var reissued = await db.Participants.SingleAsync(p => p.Id == participant.Id, ct);
        Assert.Equal(thirdTime.UtcDateTime, reissued.CheckedInAt);
        Assert.Equal(450, reissued.AmountPaid);
        Assert.Equal(0, reissued.CheckInBalance);
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class WaitForBothUpdates : DbCommandInterceptor
    {
        private int arrived;
        private readonly TaskCompletionSource allReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE participants", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref arrived) == 2)
                    allReady.TrySetResult();
                await allReady.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }

}
