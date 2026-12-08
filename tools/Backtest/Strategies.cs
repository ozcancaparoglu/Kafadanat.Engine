using Domain;

namespace Backtest;

// A strategy turns a stored run into a best-to-worst list of horse ids. New algorithms are added here
// and compared on the same runs.
public sealed record Strategy(string Name, Func<RunCase, IReadOnlyList<string>> Rank);

public static class Strategies
{
    // The share of the user's ranking (ROC) in the weights; the rest is entropy. 1.0 is the Engine as it is today.
    private static readonly double[] RocShares = [1.0, 0.9, 0.7, 0.5, 0.0];

    // Missing-data policies compared by default; --entropy adds the weight blends.
    public static IEnumerable<Strategy> All(bool entropy = false)
    {
        var worst = new MultiCriteriaDecisionEngine(1.0, MissingValuePolicy.Worst);
        var median = new MultiCriteriaDecisionEngine(1.0, MissingValuePolicy.Median);

        yield return new("Saw worst (today)", run => Analyze(worst, run).Saw.Ranking.Select(r => r.AlternativeId).ToList());
        yield return new("Saw median", run => Analyze(median, run).Saw.Ranking.Select(r => r.AlternativeId).ToList());
        yield return new("Saw drop", run => Drop(worst, run, a => a.Saw.Ranking.Select(r => r.AlternativeId).ToList()));
        yield return new("Topsis worst (today)", run => Analyze(worst, run).Topsis.Ranking.Select(r => r.AlternativeId).ToList());
        yield return new("Topsis median", run => Analyze(median, run).Topsis.Ranking.Select(r => r.AlternativeId).ToList());
        yield return new("Topsis drop", run => Drop(worst, run, a => a.Topsis.Ranking.Select(r => r.AlternativeId).ToList()));

        if (!entropy) yield break;

        foreach (var share in RocShares.Where(x => x < 1.0))
        {
            var engine = new MultiCriteriaDecisionEngine(share);
            string tag = share <= 0.0 ? "Entropy" : $"ROC {share:0.0}+Ent";
            yield return new($"Saw {tag}", run => Analyze(engine, run).Saw.Ranking.Select(r => r.AlternativeId).ToList());
            yield return new($"Topsis {tag}", run => Analyze(engine, run).Topsis.Ranking.Select(r => r.AlternativeId).ToList());
        }
    }

    // Best-to-worst horse ids for a motor as the Engine ranks it today.
    public static IReadOnlyList<string> Order(RunCase run, bool topsis)
    {
        var a = Analyze(new MultiCriteriaDecisionEngine(), run);
        return topsis
            ? a.Topsis.Ranking.Select(r => r.AlternativeId).ToList()
            : a.Saw.Ranking.Select(r => r.AlternativeId).ToList();
    }

    // TOPSIS as it is today, per horse.
    public static IReadOnlyList<TopsisAlternativeScore> TopsisToday(RunCase run) =>
        Analyze(new MultiCriteriaDecisionEngine(), run).Topsis.Ranking;

    // A value the Engine treats as missing: absent, or 0 on a cost criterion (a did-not-finish).
    public static bool IsMissing(RunCase run, HorseRow h) =>
        run.Criteria.Select((c, j) => h.Values[j] is null || (c.Direction != "Benefit" && h.Values[j] == 0)).Any(x => x);

    // How the early prototype did it: horses with any missing value are left out of the ranking and put last.
    private static List<string> Drop(IMultiCriteriaDecisionEngine engine, RunCase run, Func<EngineAnalysis, List<string>> pick)
    {
        var complete = run.Horses.Where(h => !IsMissing(run, h)).ToList();
        var all = pick(Analyze(engine, run));
        if (complete.Count < 2) return all;

        var ranked = pick(Analyze(engine, run with { Horses = complete }));
        return ranked.Concat(all.Where(id => !ranked.Contains(id))).ToList();
    }

    // Stability of the weights-shaken consensus, for the calibration report.
    public static StabilityEngineResult Stability(RunCase run, double rocShare, double perturbation)
    {
        var (criteria, alternatives) = ToDomain(run);
        var result = new MultiCriteriaDecisionEngine(rocShare).AnalyzeStability(criteria, alternatives, 1000, perturbation);
        return result.IsSuccess ? result.Value : throw new InvalidOperationException(result.Error.Description);
    }

    // TOPSIS closeness gap between the 3rd and the 4th horse (0..1): a wide gap means the top 3 stands clear.
    public static double Top3Gap(RunCase run)
    {
        var r = Analyze(new MultiCriteriaDecisionEngine(), run).Topsis.Ranking;
        return r.Count > 3 ? r[2].Closeness - r[3].Closeness : 1.0;
    }

    private static (List<Criterion>, List<Alternative>) ToDomain(RunCase run)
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

        return (criteria, alternatives);
    }

    private static EngineAnalysis Analyze(IMultiCriteriaDecisionEngine Engine, RunCase run)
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
