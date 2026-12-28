namespace Fastasys.ApiService.Modules.Voting.Domain;

internal sealed record RankedBoardgameResult(int GameId, int? Place, int FirstPreferences, int BallotAppearances);

/// <summary>
/// Tabulates one award category at a time. Implements the previous system instant-runoff approach:
/// every ballot supports its highest remaining choice, not every game on the ballot.
/// </summary>
internal static class RankedBoardgameTally
{
    /// <param name="gameIds">All eligible games in this category, including games without votes.</param>
    /// <param name="ballots">Already-authorized ballots in preference order, with at most one ballot per voter.</param>
    public static IReadOnlyList<RankedBoardgameResult> Calculate(
        IReadOnlyCollection<int> gameIds,
        IReadOnlyCollection<IReadOnlyList<int>> ballots
    )
    {
        var active = gameIds.ToHashSet();
        if (active.Count != gameIds.Count)
            throw new ArgumentException("Candidate game IDs must be unique.", nameof(gameIds));

        var rankCounts = active.ToDictionary(id => id, _ => new Dictionary<int, int>());
        var appearances = active.ToDictionary(id => id, _ => 0);
        var maxLength = 0;
        foreach (var ballot in ballots)
        {
            maxLength = Math.Max(maxLength, ballot.Count);
            var unique = new HashSet<int>();
            for (var rank = 0; rank < ballot.Count; rank++)
            {
                var game = ballot[rank];
                if (!rankCounts.TryGetValue(game, out var counts) || !unique.Add(game))
                    throw new ArgumentException("A ballot contains an unknown or duplicate game.", nameof(ballots));
                counts[rank] = counts.GetValueOrDefault(rank) + 1;
                appearances[game]++;
            }
        }

        // Do not call an uncontested game a winner when the category had no votes.
        var places = gameIds.ToDictionary(id => id, _ => (int?)null);
        while (active.Count > 0 && maxLength > 0)
        {
            var votes = active.ToDictionary(id => id, _ => 0);
            foreach (var ballot in ballots)
            {
                foreach (var game in ballot)
                {
                    if (!votes.TryGetValue(game, out var count)) continue;
                    votes[game] = count + 1;
                    break;
                }
            }

            var least = votes.Values.Min();
            var eliminated = votes.Where(pair => pair.Value == least).Select(pair => pair.Key).ToList();
            // The old system used first-, second-, and subsequent preferences as tie breakers;
            // it supported up to five. Here ballots can rank any number of eligible games.
            for (var rank = 0; rank < maxLength && eliminated.Count > 1; rank++)
            {
                var weakest = eliminated.Min(id => rankCounts[id].GetValueOrDefault(rank));
                eliminated = eliminated.Where(id => rankCounts[id].GetValueOrDefault(rank) == weakest).ToList();
            }

            // Remaining ties share a place. Eliminate the entire tied group before transferring
            // preferences so one tied game cannot receive a transfer from another.
            var place = active.Count - eliminated.Count + 1;
            foreach (var id in eliminated)
            {
                places[id] = place;
                active.Remove(id);
            }
        }

        return gameIds.Select(id => new RankedBoardgameResult(id, places[id], rankCounts[id].GetValueOrDefault(0), appearances[id]))
            .OrderBy(row => row.Place)
            .ThenBy(row => row.GameId)
            .ToArray();
    }
}
