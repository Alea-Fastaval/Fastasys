namespace Fastasys.Modules.Boardgames.Persistence;

internal sealed class Boardgame
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public int? MinPlayers { get; set; }
    public int? MaxPlayers { get; set; }
    public int? PlayingTimeMinutes { get; set; }
    public string Barcode { get; set; } = string.Empty;
    public bool IsPresent { get; set; } = true;

    public ICollection<BoardgameLoan> Loans { get; set; } = new List<BoardgameLoan>();
}

internal sealed class BoardgameLoan
{
    public int Id { get; set; }
    public int BoardgameId { get; set; }
    public Boardgame Boardgame { get; set; } = null!;
    public int ParticipantId { get; set; }
    public BorrowerIdentity Participant { get; set; } = null!;
    public DateTime LoanedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReturnedAt { get; set; }
}

internal sealed class LoanItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int TotalQuantity { get; set; }
    public int AvailableQuantity { get; set; }
}

// Deliberate read-only projection of the participant-owned principal table for the existing loan FK.
// Only these three name fields are read; this module never writes the principal.
internal sealed class BorrowerIdentity
{
    public int Id { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Nickname { get; set; } = "";
}
