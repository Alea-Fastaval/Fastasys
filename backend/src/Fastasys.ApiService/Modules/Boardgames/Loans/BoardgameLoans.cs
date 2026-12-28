using Fastasys.ApiService.Data.Entities;
using Fastasys.Modules.Boardgames.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Boardgames;

public record CheckoutBoardgameDto(int ParticipantId);

public partial class BoardgamesController
{
    [HttpGet("loans")]
    [Authorize(Policy = "BoardgameDistribution")]
    public async Task<IActionResult> GetLoans(CancellationToken ct = default)
    {
        var loans = await games.HistoryAsync(ct);
        return Ok(loans.Select(loan => new
        {
            loan.Id,
            loan.BoardgameId,
            loan.BoardgameTitle,
            loan.ParticipantId,
            ParticipantName = Participant.DisplayName(loan.FirstName, loan.LastName, loan.Nickname),
            loan.LoanedAt,
            loan.ReturnedAt,
        }).ToArray());
    }

    [HttpGet("borrowers")]
    [Authorize(Policy = "BoardgameDistribution")]
    public async Task<IActionResult> SearchBorrowers([FromQuery] string? search, CancellationToken ct)
    {
        var term = search?.Trim() ?? string.Empty;
        if (term.Length > 100)
            return BadRequest(new { message = "Search must not exceed 100 characters" });
        return Ok(await participants.SearchIdentityAsync(term, ct));
    }

    [HttpPost("{id:int}/checkout")]
    [Authorize(Policy = "BoardgameDistribution")]
    public async Task<IActionResult> Checkout(int id, [FromBody] CheckoutBoardgameDto dto, CancellationToken ct = default)
    {
        var result = await games.CheckoutAsync(id, dto.ParticipantId, ct);
        return result.Status switch
        {
            BoardgameWriteStatus.GameNotFound => NotFound(new { message = "Boardgame not found" }),
            BoardgameWriteStatus.AlreadyOnLoan => BadRequest(new { message = "Boardgame is currently on loan" }),
            BoardgameWriteStatus.BorrowerNotFound => NotFound(new { message = "Participant not found" }),
            BoardgameWriteStatus.Success => Ok(new { message = "Boardgame checked out successfully", loanId = result.LoanId }),
            _ => throw new InvalidOperationException("Unknown boardgame checkout outcome."),
        };
    }

    [HttpPost("{id:int}/return")]
    [Authorize(Policy = "BoardgameDistribution")]
    public async Task<IActionResult> Return(int id, CancellationToken ct = default)
    {
        var result = await games.ReturnAsync(id, ct);
        return result.Status == BoardgameWriteStatus.GameNotFound
            ? NotFound(new { message = "Boardgame not found" })
            : Ok(new { message = "Boardgame returned successfully" });
    }
}
