using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.Boardgames;

public record CheckoutBoardgameDto(int ParticipantId);

public partial class BoardgamesController
{
    [HttpGet("loans")]
    [Authorize(Policy = "BoardgameDistribution")]
    public async Task<IActionResult> GetLoans()
    {
        var loans = await db
            .BoardgameLoans.Include(l => l.Boardgame)
            .Include(l => l.Participant)
            .OrderByDescending(l => l.LoanedAt)
            .AsNoTracking()
            .Select(l => new
            {
                l.Id,
                l.BoardgameId,
                BoardgameTitle = l.Boardgame.Title,
                l.ParticipantId,
                ParticipantName = l.Participant.DisplayName(),
                l.LoanedAt,
                l.ReturnedAt,
            })
            .ToListAsync();

        return Ok(loans);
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
        await using var transaction = await LockGameAsync(id, ct);
        var game = await db.Boardgames.FindAsync([id], ct);
        if (game == null)
            return NotFound(new { message = "Boardgame not found" });

        if (!game.IsPresent)
            return BadRequest(new { message = "Boardgame is currently on loan" });

        if (!await participants.ExistsAsync(dto.ParticipantId, ct))
            return NotFound(new { message = "Participant not found" });

        game.IsPresent = false;
        var loan = new BoardgameLoan
        {
            BoardgameId = id,
            ParticipantId = dto.ParticipantId,
            LoanedAt = DateTime.UtcNow,
        };

        db.BoardgameLoans.Add(loan);
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);

        return Ok(new { message = "Boardgame checked out successfully", loanId = loan.Id });
    }

    [HttpPost("{id:int}/return")]
    [Authorize(Policy = "BoardgameDistribution")]
    public async Task<IActionResult> Return(int id, CancellationToken ct = default)
    {
        await using var transaction = await LockGameAsync(id, ct);
        var game = await db.Boardgames.FindAsync([id], ct);
        if (game == null)
            return NotFound(new { message = "Boardgame not found" });

        var activeLoan = await db
            .BoardgameLoans.Where(l => l.BoardgameId == id && l.ReturnedAt == null)
            .FirstOrDefaultAsync(ct);

        game.IsPresent = true;
        if (activeLoan != null)
        {
            activeLoan.ReturnedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);
        return Ok(new { message = "Boardgame returned successfully" });
    }

    // Checkout and return serialize on the same row. Availability and the history write commit together.
    private async Task<IDbContextTransaction?> LockGameAsync(int id, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
            return null;

        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM "Boardgames" WHERE "Id" = {id} FOR UPDATE""", ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
