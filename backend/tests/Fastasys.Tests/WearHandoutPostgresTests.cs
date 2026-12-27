using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Wear.Distribution;
using System.Data.Common;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fastasys.Tests;

public class WearHandoutPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task OnlyOneConcurrentConfirmationWinsAndAnOldUndoCannotRevertAReissue()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);

        var participant = new Participant
        {
            FirstName = "Test",
            LastName = "Participant",
            CategoryId = ParticipantCategory.ParticipantId,
            CheckedInAt = DateTime.UtcNow,
        };
        var price = new WearPrice
        {
            WearType = new WearType { NameDanish = "Trøje" },
            ParticipantCategoryId = ParticipantCategory.ParticipantId,
            Price = 100,
        };
        db.ParticipantWearOrders.AddRange(
            new ParticipantWearOrder { Participant = participant, WearPrice = price, Amount = 2 },
            new ParticipantWearOrder { Participant = participant, WearPrice = price, Amount = 1 }
        );
        await db.SaveChangesAsync(Ct);
        var handout = Controller(db);
        var input = new WearHandoutInputDto(participant.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var review = Success(await handout.Review(input));
        Assert.All(await db.ParticipantWearOrders.AsNoTracking().ToListAsync(Ct), line => Assert.False(line.IsReceived));
        var reviewed = new WearHandoutDecisionDto(participant.Id, review.Revision);

        // Wait at both UPDATE commands: both transactions must have accepted the same review before either
        // changes the rows. This exercises the wrapped serialization failure, not just an already-stale read.
        var barrier = new WaitForBothUpdates();
        var competingOptions = new DbContextOptionsBuilder<FastasysDbContext>(database.Options)
            .AddInterceptors(barrier).Options;
        await using var firstDb = new FastasysDbContext(competingOptions);
        await using var otherDb = new FastasysDbContext(competingOptions);
        var results = await Task.WhenAll(Controller(firstDb).Confirm(reviewed), Controller(otherDb).Confirm(reviewed));
        var first = Success(Assert.Single(results, result => result.Result is OkObjectResult));
        Assert.IsType<ConflictObjectResult>(Assert.Single(results, result => result.Result is not OkObjectResult).Result);
        Assert.All(first.Items, line => Assert.True(line.IsReceived));

        var firstUndo = new WearHandoutDecisionDto(participant.Id, first.Revision);
        db.ChangeTracker.Clear();
        var undone = Success(await handout.UndoReviewed(firstUndo));
        var again = Success(await handout.Confirm(new WearHandoutDecisionDto(participant.Id, undone.Revision)));
        Assert.NotEqual(first.Revision, again.Revision);
        Assert.IsType<ConflictObjectResult>((await handout.UndoReviewed(firstUndo)).Result);
        Assert.All(await db.ParticipantWearOrders.AsNoTracking().ToListAsync(Ct), line => Assert.True(line.IsReceived));
        var final = Success(await handout.UndoReviewed(new WearHandoutDecisionDto(participant.Id, again.Revision)));
        Assert.All(final.Items, line => Assert.False(line.IsReceived));
    }

    private sealed class WaitForBothUpdates : DbCommandInterceptor
    {
        private int arrived;
        private readonly TaskCompletionSource allReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE participant_wear_orders", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref arrived) == 2)
                    allReady.TrySetResult();
                await allReady.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }

            return result;
        }
    }

    private static WearHandoutController Controller(FastasysDbContext db) =>
        new(new WearHandoutOperations(db, NullLogger<WearHandoutController>.Instance, ParticipantModuleTestServices.Resolve<IParticipantEligibility>(db)));

    private static WearHandoutReviewDto Success(ActionResult<WearHandoutReviewDto> result) =>
        Assert.IsType<WearHandoutReviewDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
}
