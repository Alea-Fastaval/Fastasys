namespace Fastasys.Modules.Boardgames.Contracts;

public sealed record BoardgameCatalogEntry(
    int Id, string Title, string Author, string Publisher, int? MinPlayers, int? MaxPlayers,
    int? PlayingTimeMinutes, string Barcode, bool IsPresent)
{
    // Preserve the existing catalog JSON shape without serializing tracked entities.
    public IReadOnlyList<object> Loans => [];
}

public sealed record BoardgameLoanRow(int Id, int BoardgameId, string BoardgameTitle, int ParticipantId,
    string FirstName, string LastName, string Nickname, DateTime LoanedAt, DateTime? ReturnedAt);

public enum BoardgameWriteStatus { Success, GameNotFound, BorrowerNotFound, AlreadyOnLoan }

public sealed record BoardgameWriteResult(BoardgameWriteStatus Status, int? LoanId = null);

public interface IBoardgameBorrowers
{
    Task<bool> ExistsAsync(int participantId, CancellationToken ct);
}

public interface IBoardgames
{
    Task<BoardgameCatalogEntry[]> CatalogAsync(string? search, CancellationToken ct);
    Task<BoardgameLoanRow[]> HistoryAsync(CancellationToken ct);
    Task<BoardgameWriteResult> CheckoutAsync(int id, int participantId, CancellationToken ct);
    Task<BoardgameWriteResult> ReturnAsync(int id, CancellationToken ct);
}
