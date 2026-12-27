using System.Text.Json;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Modules.Voting.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Voting.Boardgames;

[ApiController]
[Route("api/boardgame-voting")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize]
public sealed class BoardgameVotingController(IConfiguration configuration, ILogger<BoardgameVotingController> logger)
    : ControllerBase
{
    private const string ViewPrivilege = "boardgame_vote_view";
    private const int MaxFileBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8,
    };

    [HttpGet("results")]
    public async Task<ActionResult<BoardgameVotingResults>> Results(CancellationToken ct)
    {
        if (!User.IsInRole("Admin") && !User.HasClaim("privilege", ViewPrivilege)) return Forbid();

        // The file is provisioned privately by the operator. No endpoint can upload, download, or edit ballots.
        var path = configuration["BoardgameVoting:SnapshotPath"];
        if (string.IsNullOrWhiteSpace(path)) return new BoardgameVotingResults(null, 0, []);
        try
        {
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > MaxFileBytes) return InvalidSnapshot();
            var bytes = new byte[(int)input.Length];
            await input.ReadExactlyAsync(bytes, ct);
            if (input.ReadByte() != -1) return InvalidSnapshot();
            var snapshot = JsonSerializer.Deserialize<Snapshot>(bytes, SnapshotJson);
            if (snapshot is not { Year: >= 1990 and <= 9999, Games.Length: <= 500, Ballots.Length: <= 10000 }
                || snapshot.Games.Any(game =>
                    game is not { Id: > 0, Title.Length: <= 250 } || string.IsNullOrWhiteSpace(game.Title)
                )
                || snapshot.Ballots.Any(ballot => ballot is not { Length: >= 1 and <= 5 }))
                return InvalidSnapshot();

            var rows = RankedBoardgameTally.Calculate(snapshot.Games.Select(game => game.Id).ToArray(), snapshot.Ballots);
            var titles = snapshot.Games.ToDictionary(game => game.Id, game => game.Title);
            return new BoardgameVotingResults(
                snapshot.Year,
                snapshot.Ballots.Length,
                rows.Select(row =>
                    new BoardgameVotingRow(row.GameId, titles[row.GameId], row.Place, row.FirstPreferences, row.BallotAppearances)
                ).ToArray()
            );
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return InvalidSnapshot();
        }
    }

    private ObjectResult InvalidSnapshot()
    {
        // Avoid exposing deployment paths, source content or rankings to the UI or the logs.
        logger.LogWarning("The private board-game award snapshot was unavailable or invalid.");
        return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Board-game voting results unavailable");
    }

    private sealed record Snapshot(int Year, Game[] Games, int[][] Ballots);
    private sealed record Game(int Id, string Title);
}

public sealed record BoardgameVotingResults(int? Year, int BallotCount, IReadOnlyList<BoardgameVotingRow> Rows);
public sealed record BoardgameVotingRow(int GameId, string Title, int? Place, int FirstPreferences, int BallotAppearances);
