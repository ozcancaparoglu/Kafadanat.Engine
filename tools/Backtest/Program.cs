using Backtest;

// dotnet run --project tools/Backtest -- <dataset.json> [--all-runs] [--entropy] [--signals] [--criteria] [--facts facts.jsonl] [--combos facts.jsonl [--no-market]]
//                                     | <races.jsonl> --search [--market] | <races.jsonl> --two-stage [--percent-rule [N]]
//                                     | <races.jsonl> --win [--market] [--quick]
if (args.Length < 1)
{
    Console.Error.WriteLine("usage: Backtest <dataset.json> [--all-runs] [--entropy] [--signals] [--criteria] [--facts facts.jsonl] [--combos facts.jsonl [--no-market]]");
    Console.Error.WriteLine("       Backtest <races.jsonl> --search [--market] | Backtest <races.jsonl> --two-stage [--percent-rule [N]] | Backtest <races.jsonl> --win [--market] [--quick]");
    return 1;
}

// These two read a races file (analysis/prepare_races.py), not a dataset of stored runs.
if (args.Contains("--win")) return WinSearch.Run(args[0], args.Contains("--market"), args.Contains("--quick"));
if (args.Contains("--two-stage")) return TwoStage.Run(args[0], args);
if (args.Contains("--search")) return Search.Run(args[0], args.Contains("--market"));

var runs = Dataset.Load(args[0]);
int total = runs.Count;
if (!args.Contains("--all-runs")) runs = Dataset.Dedupe(runs);

Console.WriteLine($"{total} stored runs, {runs.Count} counted (same race + same motor once)");

var scored = runs.Where(r => Metrics.Score(r.Horses.Select(h => h.Id).ToList(), r) is not null).ToList();
Console.WriteLine($"{scored.Count} judgeable (3+ real finishers, a winner)\n");

// How much is missing in the matrices the motors really produced.
var cells = scored.SelectMany(r => r.Horses.SelectMany(h => r.Criteria.Select((c, j) => (c, v: h.Values[j])))).ToList();
int missingCells = cells.Count(x => x.v is null || (x.c.Direction != "Benefit" && x.v == 0));
int horsesTotal = scored.Sum(r => r.Horses.Count), horsesMissing = scored.Sum(r => r.Horses.Count(h => Strategies.IsMissing(r, h)));
Console.WriteLine($"missing values: {missingCells * 100.0 / cells.Count:F1}% of cells; {horsesMissing * 100.0 / horsesTotal:F1}% of horses have at least one\n");

var comboArg = Array.IndexOf(args, "--combos");
if (comboArg >= 0)
{
    Combinations.Report(args[comboArg + 1], args.Contains("--no-market"));
    return 0;
}

var factsArg = Array.IndexOf(args, "--facts");
if (factsArg >= 0)
{
    CriterionSignals.ReportFacts(args[factsArg + 1], Dataset.Load(args[0]));
    return 0;
}

if (args.Contains("--criteria"))
{
    CriterionSignals.Report(scored, Dataset.Load(args[0]));
    return 0;
}

if (args.Contains("--signals"))
{
    HorseSignals.Report(scored);
    return 0;
}

// "Random" is what pure luck gives: each horse equally likely to be in the top 3.
double randomOverlap = scored.Average(r => 3.0 * 3 / r.Horses.Count);
double randomWinner = scored.Average(r => Math.Min(3.0, r.Horses.Count) / r.Horses.Count);
double randomFirst = scored.Average(r => 1.0 / r.Horses.Count);

Console.WriteLine($"{"strategy",-26} {"top3 hits/3",12} {"winner in top3",15} {"winner first",13} {"avg winner rank",16}");
Console.WriteLine($"{"random (luck)",-26} {randomOverlap / 3,12:P1} {randomWinner,15:P1} {randomFirst,13:P1} {scored.Average(r => (r.Horses.Count + 1) / 2.0),16:F2}");

// Paired bootstrap against the first strategy of the same algorithm (Saw with Saw, Topsis with Topsis): the 95% range of "top3 hits" difference over resampled races.
// If the range contains 0 the difference could be luck.
var baselines = new Dictionary<string, double[]>(); // per algorithm (the first word of the name): its first strategy
var rng = new Random(12345);
var resamples = Enumerable.Range(0, 2000)
    .Select(_ => Enumerable.Range(0, scored.Count).Select(_ => rng.Next(scored.Count)).ToArray())
    .ToList();

Console.WriteLine($"{"",-26} {"vs same-algorithm first: top3 hits/3 difference (95% range)",48}");
foreach (var s in Strategies.All(args.Contains("--entropy")))
{
    var scores = scored.Select(r => Metrics.Score(s.Rank(r), r)!).ToList();
    var hits = scores.Select(x => x.Overlap / 3.0).ToArray();
    string diff = "";
    string algo = s.Name.Split(' ')[0];
    if (!baselines.TryGetValue(algo, out var baseline)) baselines[algo] = hits;
    else
    {
        var d = resamples.Select(ix => ix.Average(i => hits[i] - baseline[i])).Order().ToArray();
        diff = $"{hits.Zip(baseline, (a, b) => a - b).Average() * 100,+6:F1} pts ({d[50] * 100,+5:F1} .. {d[1949] * 100,+5:F1})";
    }

    Console.WriteLine(
        $"{s.Name,-26} {scores.Average(x => x.Overlap) / 3,12:P1} {scores.Average(x => x.WinnerInTop3 ? 1.0 : 0.0),15:P1} " +
        $"{scores.Average(x => x.WinnerFirst ? 1.0 : 0.0),13:P1} {scores.Average(x => x.WinnerRank),16:F2}   {diff}");
}

// ── Does the stability say anything true? ──
// For each horse: its chance of staying in the top 3 when the weights are shaken, against how often it really
// finished in the top 3. If the numbers match, the app can show them as confidence.
foreach (var perturbation in new[] { 0.10, 0.25 })
{
    Console.WriteLine($"\nWeights shaken by +-{perturbation:P0}, 1000 simulations per race (ROC weights, as today)");
    var rows = new List<(double Top3P, bool Hit, double SetStab, double Overlap)>();
    foreach (var run in scored)
    {
        var st = Strategies.Stability(run, 1.0, perturbation);
        var actual = run.Horses.Where(h => !h.Scratched && h.Pos is >= 1).OrderBy(h => h.Pos).Take(3).Select(h => h.Id).ToHashSet();
        int overlap = st.PerAlternative.Take(3).Count(a => actual.Contains(a.AlternativeId));
        foreach (var a in st.PerAlternative)
            rows.Add((a.Top3Probability, actual.Contains(a.AlternativeId), st.Top3SetStability, overlap));
    }

    Console.WriteLine($"{"horse top-3 chance",20} {"horses",8} {"really top 3",13}");
    foreach (var (lo, hi) in new[] { (0.0, 0.01), (0.01, 0.25), (0.25, 0.5), (0.5, 0.75), (0.75, 0.95), (0.95, 1.01) })
    {
        var b = rows.Where(r => r.Top3P >= lo && r.Top3P < hi).ToList();
        if (b.Count > 0)
            Console.WriteLine($"{$"{lo:P0} - {Math.Min(hi, 1):P0}",20} {b.Count,8} {b.Average(r => r.Hit ? 1.0 : 0.0),13:P1}");
    }

    // Per race: is a stable top 3 a better top 3?
    var perRace = scored.Select(run =>
    {
        var st = Strategies.Stability(run, 1.0, perturbation);
        var actual = run.Horses.Where(h => !h.Scratched && h.Pos is >= 1).OrderBy(h => h.Pos).Take(3).Select(h => h.Id).ToHashSet();
        return (st.Top3SetStability, Hits: st.PerAlternative.Take(3).Count(a => actual.Contains(a.AlternativeId)) / 3.0);
    }).ToList();

    Console.WriteLine($"\n{"top-3 set stability",20} {"races",8} {"top3 hits/3",13}");
    foreach (var (lo, hi) in new[] { (0.0, 0.4), (0.4, 0.6), (0.6, 0.75), (0.75, 0.9), (0.9, 1.01) })
    {
        var b = perRace.Where(r => r.Top3SetStability >= lo && r.Top3SetStability < hi).ToList();
        if (b.Count > 0)
            Console.WriteLine($"{$"{lo:P0} - {Math.Min(hi, 1):P0}",20} {b.Count,8} {b.Average(r => r.Hits),13:P1}");
    }
}

// A different confidence signal: how clearly the 3rd horse is ahead of the 4th (no shaking involved).
{
    var gaps = scored.Select(run =>
    {
        var actual = run.Horses.Where(h => !h.Scratched && h.Pos is >= 1).OrderBy(h => h.Pos).Take(3).Select(h => h.Id).ToHashSet();
        var order = Strategies.All().First(x => x.Name.StartsWith("Topsis")).Rank(run);
        return (Gap: Strategies.Top3Gap(run), Hits: order.Take(3).Count(actual.Contains) / 3.0);
    }).OrderBy(x => x.Gap).ToList();

    Console.WriteLine("\nTOPSIS gap between 3rd and 4th horse, races split into four equal groups (small gap -> large gap)");
    int q = gaps.Count / 4;
    for (int i = 0; i < 4; i++)
    {
        var g = gaps.Skip(i * q).Take(i == 3 ? int.MaxValue : q).ToList();
        Console.WriteLine($"  gap {g.First().Gap:F3} .. {g.Last().Gap:F3}  races {g.Count,3}  top3 hits/3 {g.Average(x => x.Hits):P1}");
    }
}

return 0;
