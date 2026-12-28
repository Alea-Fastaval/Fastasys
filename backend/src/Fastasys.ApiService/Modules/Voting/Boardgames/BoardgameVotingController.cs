using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Voting.Boardgames;

[ApiController]
[Route("api/boardgame-voting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize]
public sealed class BoardgameVotingController(IBoardgameVotingSnapshot snapshot, ILogger<BoardgameVotingController> logger)
    : ControllerBase
{
    private const string ViewPrivilege = "boardgame_vote_view";

    [HttpGet("results")]
    public async Task<ActionResult<BoardgameVotingResults>> Results(CancellationToken ct)
    {
        if (!User.IsInRole("Admin") && !User.HasClaim("privilege", ViewPrivilege)) return Forbid();
        if (await snapshot.ReadAsync(ct) is { } result) return result;

        // Avoid exposing deployment paths, source content or rankings to the UI or the logs.
        logger.LogWarning("The private board-game award snapshot was unavailable or invalid.");
        return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Board-game voting results unavailable");
    }
}
