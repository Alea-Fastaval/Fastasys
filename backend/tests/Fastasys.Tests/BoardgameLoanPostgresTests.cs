using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Boardgames;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class BoardgameLoanPostgresTests
{
    [PostgresFact]
    public async Task RejectedCheckoutPreservesLoanAndReturnRetainsBorrowerHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        var game = new Boardgame { Title = "Synthetic loan test", Barcode = "BG-Test" };
        var participant = new Participant { FirstName = "Synthetic", LastName = "Borrower", Nickname = "Borrower nickname", IsAnnulled = true };
        await using (var setup = new FastasysDbContext(database.Options))
        {
            await setup.Database.MigrateAsync(ct);
            setup.AddRange(game, participant);
            await setup.SaveChangesAsync(ct);
        }

        await using (var db = new FastasysDbContext(database.Options))
        {
            var controller = Controller(db);
            Assert.IsType<NotFoundObjectResult>(await controller.Checkout(game.Id, new(-1), ct));
        }
        await using (var db = new FastasysDbContext(database.Options))
        {
            Assert.True((await db.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
            Assert.False(await db.BoardgameLoans.AnyAsync(l => l.BoardgameId == game.Id, ct));
            // The preexisting checkout rule permits any existing participant, including annulled participants.
            Assert.IsType<OkObjectResult>(await Controller(db).Checkout(game.Id, new(participant.Id), ct));
        }

        int loanId;
        DateTime loanedAt;
        await using (var db = new FastasysDbContext(database.Options))
        {
            var original = await db.BoardgameLoans.SingleAsync(l => l.BoardgameId == game.Id, ct);
            loanId = original.Id;
            loanedAt = original.LoanedAt;
            Assert.Equal(participant.Id, original.ParticipantId);
            Assert.Null(original.ReturnedAt);
            Assert.False((await db.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
            Assert.IsType<BadRequestObjectResult>(await Controller(db).Checkout(game.Id, new(participant.Id), ct));
        }
        await using (var db = new FastasysDbContext(database.Options))
        {
            var retained = await db.BoardgameLoans.SingleAsync(l => l.BoardgameId == game.Id, ct);
            Assert.Equal(loanId, retained.Id);
            Assert.Equal(loanedAt, retained.LoanedAt);
            Assert.Null(retained.ReturnedAt);
            Assert.False((await db.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
            Assert.IsType<OkObjectResult>(await Controller(db).Return(game.Id));
        }
        await using (var db = new FastasysDbContext(database.Options))
        {
            var returned = await db.BoardgameLoans.SingleAsync(l => l.BoardgameId == game.Id, ct);
            Assert.Equal(loanId, returned.Id);
            Assert.Equal(loanedAt, returned.LoanedAt);
            Assert.NotNull(returned.ReturnedAt);
            Assert.True((await db.Boardgames.SingleAsync(g => g.Id == game.Id, ct)).IsPresent);
            var controller = Controller(db);
            var result = Assert.IsType<OkObjectResult>(await controller.GetLoans());
            var history = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var entry = Assert.Single(history.EnumerateArray(), l => l.GetProperty("id").GetInt32() == loanId);
            Assert.Equal(game.Title, entry.GetProperty("boardgameTitle").GetString());
            Assert.Equal(participant.Id, entry.GetProperty("participantId").GetInt32());
            Assert.Equal(participant.Nickname, entry.GetProperty("participantName").GetString());
            Assert.Equal(returned.ReturnedAt, entry.GetProperty("returnedAt").GetDateTime());
            // A repeated return is still accepted without overwriting the original history.
            var returnedAt = returned.ReturnedAt;
            Assert.IsType<OkObjectResult>(await controller.Return(game.Id));
            await db.Entry(returned).ReloadAsync(ct);
            Assert.Equal(returnedAt, returned.ReturnedAt);
        }
    }

    private static BoardgamesController Controller(FastasysDbContext db) =>
        new(db, ParticipantModuleTestServices.Resolve<IParticipantEligibility>(db));
}
