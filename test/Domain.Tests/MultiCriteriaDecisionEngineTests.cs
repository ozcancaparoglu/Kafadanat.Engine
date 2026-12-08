using Domain;

namespace Domain.Tests;

[TestFixture]
public class MultiCriteriaDecisionEngineTests
{
    private readonly MultiCriteriaDecisionEngine _engine = new();

    // ── Cost criterion: 0 (DNF) or missing must not score as the best finish ────

    [Test]
    public void CostCriterion_ZeroValue_ResolvesToWorstNotBest()
    {
        // last6-style: lower finish position is better. "A" DNF'd (0); "B" and "C" have real
        // finishes, "C" (7) being the worst real one. A must resolve to the same normalized
        // score as the worst real performer (0.0), not to the best just because 0 < 4 < 7.
        var criteria = new[] { new Criterion("last6_1", 0, OptimizationType.Minimize), new Criterion("odds", 1, OptimizationType.Maximize) };
        var alternatives = new[]
        {
            new Alternative("A", new Dictionary<string, double?> { ["last6_1"] = 0, ["odds"] = 5 }),
            new Alternative("B", new Dictionary<string, double?> { ["last6_1"] = 4, ["odds"] = 5 }),
            new Alternative("C", new Dictionary<string, double?> { ["last6_1"] = 7, ["odds"] = 5 }),
        };

        var result = _engine.Analyze(criteria, alternatives);

        Assert.That(result.IsSuccess, Is.True);
        var normalizedA = NormalizedValue(result.Value, "A", "last6_1");
        Assert.That(normalizedA, Is.EqualTo(0.0));
    }

    [Test]
    public void CostCriterion_MissingValue_ResolvesSameAsZero()
    {
        var criteria = new[] { new Criterion("last6_1", 0, OptimizationType.Minimize), new Criterion("odds", 1, OptimizationType.Maximize) };
        var alternatives = new[]
        {
            new Alternative("A", new Dictionary<string, double?> { ["last6_1"] = null, ["odds"] = 5 }),
            new Alternative("B", new Dictionary<string, double?> { ["last6_1"] = 4, ["odds"] = 5 }),
            new Alternative("C", new Dictionary<string, double?> { ["last6_1"] = 7, ["odds"] = 5 }),
        };

        var result = _engine.Analyze(criteria, alternatives);

        Assert.That(result.IsSuccess, Is.True);
        var normalizedA = NormalizedValue(result.Value, "A", "last6_1");
        Assert.That(normalizedA, Is.EqualTo(0.0));
    }

    // ── Benefit criterion: missing must not score as best; a real 0 is untouched ─

    [Test]
    public void BenefitCriterion_MissingValue_ResolvesToWorst()
    {
        var criteria = new[] { new Criterion("win_rate", 0, OptimizationType.Maximize), new Criterion("odds", 1, OptimizationType.Maximize) };
        var alternatives = new[]
        {
            new Alternative("A", new Dictionary<string, double?> { ["win_rate"] = null, ["odds"] = 5 }),
            new Alternative("B", new Dictionary<string, double?> { ["win_rate"] = 10, ["odds"] = 5 }),
            new Alternative("C", new Dictionary<string, double?> { ["win_rate"] = 20, ["odds"] = 5 }),
        };

        var result = _engine.Analyze(criteria, alternatives);

        Assert.That(result.IsSuccess, Is.True);
        var normalizedA = NormalizedValue(result.Value, "A", "win_rate");
        Assert.That(normalizedA, Is.EqualTo(0.0));
    }

    [Test]
    public void BenefitCriterion_RealZero_IsNotTreatedAsMissing()
    {
        // A real 0% win rate is already the worst possible value for a Benefit criterion —
        // it must normalize the same as if it were the literal min, not get bumped up.
        var criteria = new[] { new Criterion("win_rate", 0, OptimizationType.Maximize), new Criterion("odds", 1, OptimizationType.Maximize) };
        var alternatives = new[]
        {
            new Alternative("A", new Dictionary<string, double?> { ["win_rate"] = 0, ["odds"] = 5 }),
            new Alternative("B", new Dictionary<string, double?> { ["win_rate"] = 10, ["odds"] = 5 }),
        };

        var result = _engine.Analyze(criteria, alternatives);

        Assert.That(result.IsSuccess, Is.True);
        Assert.That(NormalizedValue(result.Value, "A", "win_rate"), Is.EqualTo(0.0));
    }

    // ── All-missing column: neutral tie, run still succeeds ─────────────────────

    [Test]
    public void AllAlternativesMissingForCriterion_DoesNotFailAndTiesNeutrally()
    {
        var criteria = new[] { new Criterion("last6_6", 0, OptimizationType.Minimize), new Criterion("odds", 1, OptimizationType.Maximize) };
        var alternatives = new[]
        {
            new Alternative("A", new Dictionary<string, double?> { ["last6_6"] = null, ["odds"] = 5 }),
            new Alternative("B", new Dictionary<string, double?> { ["last6_6"] = null, ["odds"] = 8 }),
        };

        var result = _engine.Analyze(criteria, alternatives);

        Assert.That(result.IsSuccess, Is.True);
        foreach (var alt in result.Value.Saw.Ranking)
        {
            var contribution = alt.Breakdown.First(b => b.Key == "last6_6");
            Assert.That(contribution.Normalized, Is.EqualTo(0.5));
        }
    }

    // ── Entropy blend (rocShare < 1) ────────────────────────────────────────────

    private static (Criterion[] criteria, Alternative[] alternatives) ThreeCriteriaRace()
    {
        // "flat" is the user's top criterion but every horse is equal on it; "spread" separates them.
        var criteria = new[]
        {
            new Criterion("flat", 0, OptimizationType.Maximize),
            new Criterion("spread", 1, OptimizationType.Maximize),
            new Criterion("cost", 2, OptimizationType.Minimize),
        };
        var alternatives = new[]
        {
            new Alternative("A", new Dictionary<string, double?> { ["flat"] = 5, ["spread"] = 1, ["cost"] = 9 }),
            new Alternative("B", new Dictionary<string, double?> { ["flat"] = 5, ["spread"] = 4, ["cost"] = 3 }),
            new Alternative("C", new Dictionary<string, double?> { ["flat"] = 5, ["spread"] = 9, ["cost"] = 6 }),
            new Alternative("D", new Dictionary<string, double?> { ["flat"] = 5, ["spread"] = 2, ["cost"] = 1 }),
        };
        return (criteria, alternatives);
    }

    [Test]
    public void RocShareOne_IsTheSameAsTheDefaultEngine()
    {
        var (criteria, alternatives) = ThreeCriteriaRace();

        var today = _engine.Analyze(criteria, alternatives).Value;
        var explicitOne = new MultiCriteriaDecisionEngine(1.0).Analyze(criteria, alternatives).Value;

        Assert.That(explicitOne.Weights.Select(w => w.Weight), Is.EqualTo(today.Weights.Select(w => w.Weight)));
        Assert.That(explicitOne.Topsis.Ranking.Select(r => r.AlternativeId),
            Is.EqualTo(today.Topsis.Ranking.Select(r => r.AlternativeId)));
    }

    [Test]
    public void EntropyOnly_GivesAColumnWithNoSpreadZeroWeight_AndWeightsSumToOne()
    {
        var (criteria, alternatives) = ThreeCriteriaRace();

        var weights = new MultiCriteriaDecisionEngine(0.0).Analyze(criteria, alternatives).Value.Weights;

        Assert.That(weights.First(w => w.Key == "flat").Weight, Is.EqualTo(0.0).Within(1e-12));
        Assert.That(weights.Sum(w => w.Weight), Is.EqualTo(1.0).Within(1e-9));
    }

    [Test]
    public void Blend_WeightsSumToOne_AndTheTopCriterionKeepsMoreThanEntropyAlone()
    {
        var (criteria, alternatives) = ThreeCriteriaRace();

        var blended = new MultiCriteriaDecisionEngine(0.7).Analyze(criteria, alternatives).Value.Weights;

        Assert.That(blended.Sum(w => w.Weight), Is.EqualTo(1.0).Within(1e-9));
        Assert.That(blended.First(w => w.Key == "flat").Weight, Is.GreaterThan(0.0));
    }

    [Test]
    public void EntropyOnly_WhenNoColumnHasAnySpread_FallsBackToRocWeights()
    {
        var criteria = new[] { new Criterion("a", 0, OptimizationType.Maximize), new Criterion("b", 1, OptimizationType.Maximize) };
        var alternatives = new[]
        {
            new Alternative("X", new Dictionary<string, double?> { ["a"] = 3, ["b"] = 3 }),
            new Alternative("Y", new Dictionary<string, double?> { ["a"] = 3, ["b"] = 3 }),
        };

        var weights = new MultiCriteriaDecisionEngine(0.0).Analyze(criteria, alternatives).Value.Weights;

        Assert.That(weights.Select(w => w.Weight), Is.EqualTo(new[] { 0.75, 0.25 }).Within(1e-12));
    }

    [TestCase(-0.1)]
    [TestCase(1.1)]
    [TestCase(double.NaN)]
    public void RocShare_OutsideZeroToOne_IsRejected(double share) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new MultiCriteriaDecisionEngine(share));

    // ── Stability (Monte Carlo on the weights) ──────────────────────────────────

    [Test]
    public void Stability_IsDeterministicForASeed_AndProbabilitiesAreConsistent()
    {
        var (criteria, alternatives) = ThreeCriteriaRace();

        var first = _engine.AnalyzeStability(criteria, alternatives, 500, 0.2, seed: 7).Value;
        var again = _engine.AnalyzeStability(criteria, alternatives, 500, 0.2, seed: 7).Value;

        Assert.That(again.PerAlternative.Select(a => a.Top3Probability),
            Is.EqualTo(first.PerAlternative.Select(a => a.Top3Probability)));
        Assert.That(first.PerAlternative.Sum(a => a.WinProbability), Is.EqualTo(1.0).Within(1e-9));
        Assert.That(first.PerAlternative.Sum(a => a.Top3Probability), Is.EqualTo(3.0).Within(1e-9));
        Assert.That(first.PerAlternative.Select(a => a.ConsensusPosition), Is.EqualTo(new[] { 1, 2, 3, 4 }));
    }

    [Test]
    public void Stability_NoShake_MeansEverythingStaysTheSame()
    {
        var (criteria, alternatives) = ThreeCriteriaRace();

        var result = _engine.AnalyzeStability(criteria, alternatives, 50, 0.0).Value;

        Assert.That(result.WinnerStability, Is.EqualTo(1.0));
        Assert.That(result.Top3SetStability, Is.EqualTo(1.0));
        Assert.That(result.PerAlternative[0].WinProbability, Is.EqualTo(1.0));
    }

    [Test]
    public void Stability_TwoHorses_BothAlwaysInTheTopThree()
    {
        var criteria = new[] { new Criterion("a", 0, OptimizationType.Maximize), new Criterion("b", 1, OptimizationType.Maximize) };
        var alternatives = new[]
        {
            new Alternative("X", new Dictionary<string, double?> { ["a"] = 1, ["b"] = 2 }),
            new Alternative("Y", new Dictionary<string, double?> { ["a"] = 2, ["b"] = 1 }),
        };

        var result = _engine.AnalyzeStability(criteria, alternatives, 20, 0.1).Value;

        Assert.That(result.PerAlternative.All(a => a.Top3Probability == 1.0), Is.True);
    }

    [TestCase(0, 0.1)]
    [TestCase(10, -0.1)]
    [TestCase(10, 1.0)]
    public void Stability_BadParameters_AreRefused(int simulations, double perturbation)
    {
        var (criteria, alternatives) = ThreeCriteriaRace();

        Assert.That(_engine.AnalyzeStability(criteria, alternatives, simulations, perturbation).IsFailure, Is.True);
    }

    private static double NormalizedValue(EngineAnalysis analysis, string alternativeId, string criterionKey) =>
        analysis.Saw.Ranking
            .First(r => r.AlternativeId == alternativeId).Breakdown
            .First(b => b.Key == criterionKey)
            .Normalized;
}