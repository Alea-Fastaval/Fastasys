using Fastasys.ApiService.Modules.Voting.Domain;

namespace Fastasys.Tests;

public class RankedBoardgameTallyTests
{
    [Fact]
    public void TransfersAWholeBallotToItsNextRemainingChoice()
    {
        var result = RankedBoardgameTally.Calculate([1, 2, 3], [[1], [1], [1], [2], [2], [3, 2], [3, 2]]);
        Assert.Equal([2, 1, 3], result.Select(row => row.GameId));
        Assert.Equal([1, 2, 3], result.Select(row => row.Place!.Value));
        Assert.Equal([2, 3, 2], result.Select(row => row.FirstPreferences));
    }

    [Fact]
    public void AppearanceOnManyBallotsDoesNotAutomaticallyWin()
    {
        var result = RankedBoardgameTally.Calculate([1, 2], [[1, 2], [1, 2], [1], [2], [2]]);
        Assert.Equal(1, result[0].GameId);
        Assert.Equal(4, result[1].BallotAppearances);
    }

    [Fact]
    public void ATrueTieSharesPlaceRegardlessOfInputOrder()
    {
        var result = RankedBoardgameTally.Calculate([3, 2, 1], [[2], [1]]);
        Assert.Equal([1, 2, 3], result.Select(row => row.GameId));
        Assert.Equal([1, 1, 3], result.Select(row => row.Place!.Value));
    }

    [Fact]
    public void LaterPreferencesBreakTiesAndRankingsMayExceedFiveEntries()
    {
        var result = RankedBoardgameTally.Calculate([1, 2, 3, 4, 5, 6, 7], [[1, 3, 4, 5, 6, 2], [2], [7, 1]]);
        Assert.Equal(1, result[0].GameId);
        Assert.Equal(1, Assert.Single(result, row => row.GameId == 6).BallotAppearances);
    }

    [Fact]
    public void NoBallotsGiveNoWinner()
    {
        var result = RankedBoardgameTally.Calculate([1, 2], [[], []]);
        Assert.All(result, row => Assert.Null(row.Place));
    }

    [Fact]
    public void RejectsUnknownAndRepeatedChoices()
    {
        Assert.Throws<ArgumentException>(() => RankedBoardgameTally.Calculate([1, 2], [[1, 3]]));
        Assert.Throws<ArgumentException>(() => RankedBoardgameTally.Calculate([1, 2], [[1, 1]]));
    }
}
