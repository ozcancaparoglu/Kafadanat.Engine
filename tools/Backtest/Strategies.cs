using Domain;

namespace Backtest;

// A strategy turns a stored run into a best-to-worst list of horse ids. New algorithms are added here
// and compared on the same runs.
public sealed record Strategy(string Name, Func<RunCase, IReadOnlyList<string>> Rank);

public static class Strategies
{
    private static readonly IMultiCriteriaDecisionEngine Engine = new MultiCriteriaDecisionEngine();

    public static IEnumerable<Strategy> All()
    {
        yield return new("Saw (today)", run => Analyze(run).Saw.Ranking.Select(r => r.AlternativeId).ToList());
        yield return new("Topsis (today)", run => Analyze(run).Topsis.Ranking.Select(r => r.AlternativeId).ToList());
    }

    private static EngineAnalysis Analyze(RunCase run)
    {
        var criteria = run.Criteria
            .Select(c => new Criterion(c.Key, c.Rank,
                c.Direction == "Benefit" ? OptimizationType.Maximize : OptimizationType.Minimize))
            .ToList();

        var alternatives = run.Horses
            .Select(h => new Alternative(h.Id, run.Criteria
                .Select((c, j) => (c.Key, V: h.Values[j]))
                .ToDictionary(x => x.Key, x => x.V)))
            .ToList();

        var result = Engine.Analyze(criteria, alternatives);
        return result.IsSuccess ? result.Value : throw new InvalidOperationException(result.Error.Description);
    }
}
