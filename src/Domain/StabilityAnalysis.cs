using Occanc.SharedKernel;

namespace Domain;

// How much the ranking depends on the exact weights. The weights are shaken by +-perturbation (a share, 0.10 =
// +-10 %) many times; each time SAW and TOPSIS rank the horses again and the two positions are averaged into one
// consensus position. A horse that stays in the top 3 under every shake is a safer pick than one that is in it by a
// hair. Deterministic for a given seed, so the same run always gives the same numbers.
public sealed record StabilityEngineResult(
    int Simulations,
    double Perturbation,
    double WinnerStability,
    double Top3SetStability,
    IReadOnlyList<AlternativeStability> PerAlternative);

// Ordered by the consensus position of the unshaken weights, best first.
public sealed record AlternativeStability(
    string AlternativeId,
    int ConsensusPosition,
    double WinProbability,
    double Top3Probability,
    double MeanPosition);

public sealed partial class MultiCriteriaDecisionEngine
{
    public Result<StabilityEngineResult> AnalyzeStability(
        IReadOnlyList<Criterion> criteria,
        IReadOnlyList<Alternative> alternatives,
        int simulations = 1000,
        double perturbation = 0.10,
        int seed = 20261208)
    {
        if (simulations < 1) return Result.Failure<StabilityEngineResult>(EngineErrors.InvalidSimulationCount);
        if (!double.IsFinite(perturbation) || perturbation < 0 || perturbation >= 1)
            return Result.Failure<StabilityEngineResult>(EngineErrors.InvalidPerturbation);

        var error = Validate(criteria, alternatives);
        if (error is not null) return Result.Failure<StabilityEngineResult>(error);

        var sorted = criteria.OrderBy(c => c.Rank).ToList();
        var resolved = ResolveEffectiveValues(sorted, alternatives);
        var baseWeights = ComputeWeights(sorted, alternatives, resolved);

        var baseline = ConsensusOrder(sorted, alternatives, resolved, baseWeights);
        var baselineTop3 = baseline.Take(3).ToHashSet();
        int top = Math.Min(3, alternatives.Count);

        var wins = alternatives.ToDictionary(a => a.Id, _ => 0);
        var inTop3 = alternatives.ToDictionary(a => a.Id, _ => 0);
        var positionSum = alternatives.ToDictionary(a => a.Id, _ => 0.0);
        int sameWinner = 0, sameTop3 = 0;

        var rng = new Random(seed);
        for (int s = 0; s < simulations; s++)
        {
            var shaken = Shake(baseWeights, perturbation, rng);
            var order = ConsensusOrder(sorted, alternatives, resolved, shaken);

            wins[order[0]]++;
            if (order[0] == baseline[0]) sameWinner++;
            if (order.Take(top).ToHashSet().SetEquals(baselineTop3)) sameTop3++;
            for (int i = 0; i < order.Count; i++)
            {
                positionSum[order[i]] += i + 1;
                if (i < top) inTop3[order[i]]++;
            }
        }

        var perAlternative = baseline
            .Select((id, i) => new AlternativeStability(
                id, i + 1,
                (double)wins[id] / simulations,
                (double)inTop3[id] / simulations,
                positionSum[id] / simulations))
            .ToList();

        return Result.Success(new StabilityEngineResult(
            simulations, perturbation,
            (double)sameWinner / simulations,
            (double)sameTop3 / simulations,
            perAlternative));
    }

    // Ids best to worst: the average of the SAW and TOPSIS positions, a tie going to TOPSIS.
    private static List<string> ConsensusOrder(
        IReadOnlyList<Criterion> sorted,
        IReadOnlyList<Alternative> alternatives,
        Dictionary<string, Dictionary<string, double>> resolved,
        Dictionary<string, double> weights)
    {
        var saw = ComputeSaw(sorted, alternatives, resolved, weights).Ranking
            .ToDictionary(r => r.AlternativeId, r => r.Position);
        var topsis = ComputeTopsis(sorted, alternatives, resolved, weights).Ranking
            .ToDictionary(r => r.AlternativeId, r => r.Position);

        return alternatives
            .Select(a => a.Id)
            .OrderBy(id => saw[id] + topsis[id])
            .ThenBy(id => topsis[id])
            .ThenBy(id => id, StringComparer.Ordinal)
            .ToList();
    }

    private static Dictionary<string, double> Shake(
        Dictionary<string, double> weights, double perturbation, Random rng)
    {
        var shaken = weights.ToDictionary(kv => kv.Key, kv => kv.Value * (1 + (rng.NextDouble() * 2 - 1) * perturbation));
        double total = shaken.Values.Sum();
        return shaken.ToDictionary(kv => kv.Key, kv => kv.Value / total);
    }
}
