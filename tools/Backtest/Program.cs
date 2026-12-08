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

Console.WriteLine($"{"strategy",-18} {"top3 hits/3",12} {"winner in top3",15} {"winner first",13} {"avg winner rank",16}");
Console.WriteLine($"{"random (luck)",-18} {randomOverlap / 3,12:P1} {randomWinner,15:P1} {randomFirst,13:P1} {scored.Average(r => (r.Horses.Count + 1) / 2.0),16:F2}");

foreach (var s in Strategies.All())
{
    var scores = scored.Select(r => Metrics.Score(s.Rank(r), r)!).ToList();
    Console.WriteLine(
        $"{s.Name,-18} {scores.Average(x => x.Overlap) / 3,12:P1} {scores.Average(x => x.WinnerInTop3 ? 1.0 : 0.0),15:P1} " +
        $"{scores.Average(x => x.WinnerFirst ? 1.0 : 0.0),13:P1} {scores.Average(x => x.WinnerRank),16:F2}");
}

return 0;
