using Backtest;

// dotnet run --project tools/Backtest -- <dataset.json> [--all-runs]
if (args.Length < 1)
{
    Console.Error.WriteLine("usage: Backtest <dataset.json> [--all-runs]");
    return 1;
}

var runs = Dataset.Load(args[0]);
int total = runs.Count;
if (!args.Contains("--all-runs")) runs = Dataset.Dedupe(runs);

Console.WriteLine($"{total} stored runs, {runs.Count} counted (same race + same motor once)");

var scored = runs.Where(r => Metrics.Score(r.Horses.Select(h => h.Id).ToList(), r) is not null).ToList();
Console.WriteLine($"{scored.Count} judgeable (3+ real finishers, a winner)\n");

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
foreach (var s in Strategies.All())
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

return 0;
