namespace Backtest;

public sealed record CaseScore(int Overlap, bool WinnerInTop3, bool WinnerFirst, int WinnerRank, int Horses);

public static class Metrics
{
    // predicted: horse ids best to worst. Returns null when the race has no three real finishers
    // (nothing to judge the top 3 against).
    public static CaseScore? Score(IReadOnlyList<string> predicted, RunCase run)
    {
        var actual = run.Horses
            .Where(h => !h.Scratched && h.Pos is >= 1)
            .OrderBy(h => h.Pos)
            .ToList();

        if (actual.Count < 3 || actual[0].Pos != 1) return null;

        var actualTop3 = actual.Take(3).Select(h => h.Id).ToHashSet();
        var predTop3 = predicted.Take(3).ToHashSet();
        int winnerRank = predicted.ToList().IndexOf(actual[0].Id) + 1;

        return new CaseScore(
            predTop3.Count(actualTop3.Contains),
            winnerRank is >= 1 and <= 3,
            winnerRank == 1,
            winnerRank,
            predicted.Count);
    }
}
