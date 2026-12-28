using Fastasys.Modules.Boardgames.Contracts;
using Fastasys.Modules.Boardgames.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Modules.Boardgames.Loans;

internal sealed class BoardgameOperations(BoardgamesDbContext db, IBoardgameBorrowers borrowers) : IBoardgames
{
    public Task<BoardgameCatalogEntry[]> CatalogAsync(string? search, CancellationToken ct)
    {
        var query = db.Boardgames.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(game => game.Title.Contains(search) || game.Author.Contains(search) || game.Barcode.Contains(search));
        return query.Select(game => new BoardgameCatalogEntry(game.Id, game.Title, game.Author, game.Publisher,
            game.MinPlayers, game.MaxPlayers, game.PlayingTimeMinutes, game.Barcode, game.IsPresent)).ToArrayAsync(ct);
    }

    public Task<BoardgameLoanRow[]> HistoryAsync(CancellationToken ct) =>
        db.BoardgameLoans.AsNoTracking().OrderByDescending(loan => loan.LoanedAt)
            .Select(loan => new BoardgameLoanRow(loan.Id, loan.BoardgameId, loan.Boardgame.Title, loan.ParticipantId,
                loan.Participant.FirstName, loan.Participant.LastName, loan.Participant.Nickname, loan.LoanedAt, loan.ReturnedAt))
            .ToArrayAsync(ct);

    public async Task<BoardgameWriteResult> CheckoutAsync(int id, int participantId, CancellationToken ct)
    {
        await using var transaction = await LockGameAsync(id, ct);
        var game = await db.Boardgames.FindAsync([id], ct);
        if (game is null) return new(BoardgameWriteStatus.GameNotFound);
        if (!game.IsPresent) return new(BoardgameWriteStatus.AlreadyOnLoan);
        if (!await borrowers.ExistsAsync(participantId, ct)) return new(BoardgameWriteStatus.BorrowerNotFound);

        game.IsPresent = false;
        var loan = new BoardgameLoan { BoardgameId = id, ParticipantId = participantId, LoanedAt = DateTime.UtcNow };
        db.BoardgameLoans.Add(loan);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(BoardgameWriteStatus.Success, loan.Id);
    }

    public async Task<BoardgameWriteResult> ReturnAsync(int id, CancellationToken ct)
    {
        await using var transaction = await LockGameAsync(id, ct);
        var game = await db.Boardgames.FindAsync([id], ct);
        if (game is null) return new(BoardgameWriteStatus.GameNotFound);

        var activeLoan = await db.BoardgameLoans
            .Where(loan => loan.BoardgameId == id && loan.ReturnedAt == null).FirstOrDefaultAsync(ct);
        game.IsPresent = true;
        if (activeLoan is not null) activeLoan.ReturnedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(BoardgameWriteStatus.Success);
    }

    private Task<IDbContextTransaction?> LockGameAsync(int id, CancellationToken ct) =>
        PostgresWriteLock.AcquireAsync(db, $"""SELECT 1 FROM "Boardgames" WHERE "Id" = {id} FOR UPDATE""", ct);
}
