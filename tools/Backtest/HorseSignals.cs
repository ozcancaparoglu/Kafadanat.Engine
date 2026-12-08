using Domain;

namespace Backtest;

// Looks for a per-horse signal in TOPSIS beyond its rank: S+ (distance to the ideal), S- (distance to the worst),
// their balance. Every horse of every judgeable race is one row.
public static class HorseSignals
{
    public sealed record Row(int Rank, int Field, double SPlus, double SMinus, double Closeness, double Lead, bool Won, bool Top3)
    {
        // 0 = S+ and S- equal (the horse sits in the middle), 1 = at one of the extremes.
        public double Imbalance => SPlus + SMinus > 1e-12 ? Math.Abs(SMinus - SPlus) / (SPlus + SMinus) : 1;

        // How close the horse is to the race's best closeness (1 = it is the best).
        public double Relative => Lead > 1e-12 ? Closeness / Lead : 0;

        // Top-3 hit relative to luck for that field size (1 = no better than blind picking).
        public double Lift => (Top3 ? 1.0 : 0.0) / (Math.Min(3.0, Field) / Field);
    }

    public static void Report(IReadOnlyList<RunCase> scored)
    {
        var rows = new List<Row>();
        foreach (var run in scored)
        {
            var actual = run.Horses.Where(h => !h.Scratched && h.Pos is >= 1).OrderBy(h => h.Pos).ToList();
            var top3 = actual.Take(3).Select(h => h.Id).ToHashSet();
            var winner = actual[0].Id;
            var ranking = Strategies.TopsisToday(run);
            double lead = ranking.Max(r => r.Closeness);
            rows.AddRange(ranking.Select(r => new Row(
                r.Position, ranking.Count, r.SPlus, r.SMinus, r.Closeness, lead,
                r.AlternativeId == winner, top3.Contains(r.AlternativeId))));
        }

        Console.WriteLine($"\n── TOPSIS per-horse signals: {rows.Count} horses in {scored.Count} races ──");
        Console.WriteLine($"overall: wins {rows.Average(r => r.Won ? 1.0 : 0.0):P1}, top 3 {rows.Average(r => r.Top3 ? 1.0 : 0.0):P1}\n");

        Table("by TOPSIS rank (what we have)",
            rows, r => r.Rank, [(1, 1), (2, 2), (3, 3), (4, 5), (6, 8), (9, 99)], v => $"rank {v}");

        Table("by closeness S-/(S+ + S-)",
            rows, r => r.Closeness, [(0.0, 0.2), (0.2, 0.35), (0.35, 0.5), (0.5, 0.65), (0.65, 0.8), (0.8, 1.01)], v => $"{v:F2}");

        Table("by imbalance |S- - S+| / (S+ + S-)  (0 = S+ and S- equal)",
            rows, r => r.Imbalance, [(0.0, 0.1), (0.1, 0.25), (0.25, 0.5), (0.5, 0.75), (0.75, 1.01)], v => $"{v:F2}");

        ClosenessWithinRank(rows);

        // The question that matters: among horses of the SAME rank, does being in the middle (balanced) add anything?
        Console.WriteLine("\nsame rank, balanced vs extreme (split at the median imbalance of that rank group)");
        Console.WriteLine($"{"rank group",-12} {"balanced: n",12} {"top3",7} {"win",7}   {"extreme: n",11} {"top3",7} {"win",7}");
        foreach (var (lo, hi) in new[] { (1, 3), (4, 6), (7, 99) })
        {
            var g = rows.Where(r => r.Rank >= lo && r.Rank <= hi).ToList();
            double median = g.Select(r => r.Imbalance).Order().ElementAt(g.Count / 2);
            var bal = g.Where(r => r.Imbalance < median).ToList();
            var ext = g.Where(r => r.Imbalance >= median).ToList();
            Console.WriteLine(
                $"{$"{lo}-{Math.Min(hi, 99)}",-12} {bal.Count,12} {bal.Average(r => r.Top3 ? 1.0 : 0.0),7:P1} {bal.Average(r => r.Won ? 1.0 : 0.0),7:P1}   " +
                $"{ext.Count,11} {ext.Average(r => r.Top3 ? 1.0 : 0.0),7:P1} {ext.Average(r => r.Won ? 1.0 : 0.0),7:P1}");
        }
    }

    public static void ClosenessWithinRank(List<Row> rows)
    {
        // Imbalance and closeness overlap (a horse in the middle has closeness near 0.5). Take rank out of the picture
        // and ask whether the closeness number itself says more than the position does.
        Console.WriteLine("\nsame rank, low vs high closeness (split at the median closeness of that rank group)");
        Console.WriteLine($"{"rank group",-12} {"low: n",8} {"close",6} {"top3",7} {"win",7}   {"high: n",8} {"close",6} {"top3",7} {"win",7}");
        foreach (var (lo, hi) in new[] { (1, 1), (2, 3), (4, 5), (6, 8), (9, 99) })
        {
            var g = rows.Where(r => r.Rank >= lo && r.Rank <= hi).ToList();
            double median = g.Select(r => r.Closeness).Order().ElementAt(g.Count / 2);
            var low = g.Where(r => r.Closeness < median).ToList();
            var high = g.Where(r => r.Closeness >= median).ToList();
            Console.WriteLine(
                $"{$"{lo}-{Math.Min(hi, 99)}",-12} {low.Count,8} {low.Average(r => r.Closeness),6:F2} {low.Average(r => r.Top3 ? 1.0 : 0.0),7:P1} {low.Average(r => r.Won ? 1.0 : 0.0),7:P1}   " +
                $"{high.Count,8} {high.Average(r => r.Closeness),6:F2} {high.Average(r => r.Top3 ? 1.0 : 0.0),7:P1} {high.Average(r => r.Won ? 1.0 : 0.0),7:P1}");
        }
    }

    private static void Table<T>(string title, List<Row> rows, Func<Row, T> key, (T lo, T hi)[] bins, Func<T, string> label)
        where T : IComparable<T>
    {
        Console.WriteLine($"\n{title}");
        Console.WriteLine($"{"",-16} {"horses",7} {"wins",7} {"top 3",7} {"top-3 lift",11}");
        foreach (var (lo, hi) in bins)
        {
            var b = rows.Where(r => key(r).CompareTo(lo) >= 0 && key(r).CompareTo(hi) < 0
                                    || (typeof(T) == typeof(int) && key(r).CompareTo(hi) == 0 && key(r).CompareTo(lo) >= 0)).ToList();
            if (b.Count == 0) continue;
            Console.WriteLine($"{$"{label(lo)}..{label(hi)}",-16} {b.Count,7} {b.Average(r => r.Won ? 1.0 : 0.0),7:P1} " +
                              $"{b.Average(r => r.Top3 ? 1.0 : 0.0),7:P1} {b.Average(r => r.Lift),10:F2}x");
        }
    }
}
