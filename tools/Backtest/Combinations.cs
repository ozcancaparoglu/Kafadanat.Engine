using System.Text.Json;

namespace Backtest;

// Whole motors (several criteria, ranked, with a direction) tried on every race with a result, with the Engine as it
// is. Hand-made motors, and a greedy search that picks criteria one by one on the older races and is judged only on
// the newer ones it never saw (otherwise the search would just learn the past).
public static class Combinations
{
    private sealed record FactsHorse(string Id, int Pos, Dictionary<string, double> Facts);
    private sealed record FactsRace(string RaceId, string Date, List<FactsHorse> Horses);

    // The direction the single-criterion test found for each useful catalog fact.
    private static readonly (string Key, bool Higher)[] Pool =
    [
        ("agf.percent", true), ("gny.odds", false), ("jockey.win_rate_1", true), ("jockey.win_rate_2", true),
        ("jockey.win_rate_3", true), ("horse.handicap", true), ("horse.last6_6", false), ("horse.last6_5", false),
        ("horse.last6_4", false), ("horse.last6_3", false), ("horse.last6_1", false), ("horse.win_rate_1", true),
        ("horse.win_rate_2", true), ("owner.win_rate_1", true), ("horse.weight", true), ("s20.score", true),
        ("training.400m", false), ("trainer.win_rate_1", true), ("horse.time_here", false),
        ("kf.form_log", true), ("kf.form_share", true), // only in a file prepared with the form-score model (analysis/)
    ];

    // What TJK publishes around noon on race day: a run made before that has these columns empty.
    private static readonly HashSet<string> Market = ["agf.percent", "gny.odds"];

    private static readonly (string Name, string[] Keys)[] Handmade =
    [
        ("AGF alone", ["agf.percent"]),
        ("Market: AGF + odds", ["agf.percent", "gny.odds"]),
        ("Form: last6_6 + win rate + handicap", ["horse.last6_6", "horse.win_rate_1", "horse.handicap"]),
        ("People: jockey + trainer + owner", ["jockey.win_rate_1", "trainer.win_rate_1", "owner.win_rate_1"]),
        ("No market: jockey, handicap, last race, weight", ["jockey.win_rate_1", "horse.handicap", "horse.last6_6", "horse.weight"]),
        ("AGF, jockey, handicap, last race", ["agf.percent", "jockey.win_rate_1", "horse.handicap", "horse.last6_6"]),
        ("AGF, odds, jockey, handicap, last race, weight", ["agf.percent", "gny.odds", "jockey.win_rate_1", "horse.handicap", "horse.last6_6", "horse.weight"]),
        ("A typical user motor (jockey, weight low, 400m)", ["jockey.win_rate_1", "horse.weight!", "training.400m"]),
        ("Form score alone", ["kf.form_log"]),
        ("Form score + jockey, weight, 400m (log)", ["kf.form_log", "jockey.win_rate_1", "horse.weight", "training.400m"]),
        ("Form score + jockey, weight, 400m (share %)", ["kf.form_share", "jockey.win_rate_1", "horse.weight", "training.400m"]),
        ("Form score + AGF (log)", ["agf.percent", "kf.form_log"]),
        ("Form score, last race, jockey", ["kf.form_share", "horse.last6_6", "jockey.win_rate_1"]),
        ("AGF, form score, last race, jockey", ["agf.percent", "kf.form_share", "horse.last6_6", "jockey.win_rate_1"]),
        ("AGF, age low, form score, last race, jockey", ["agf.percent", "horse.age!", "kf.form_share", "horse.last6_6", "jockey.win_rate_1"]),
    ];

    // beforeMarket: AGF and the odds are left empty, as the Engine sees them in a run made before TJK publishes them.
    public static void Report(string factsPath, bool beforeMarket = false)
    {
        var races = Load(factsPath).OrderBy(r => r.Date).ToList();
        int cut = (int)(races.Count * 0.6);
        var train = races.Take(cut).ToList();
        var test = races.Skip(cut).ToList();
        Console.WriteLine($"\n── Motors on every race with a result: {races.Count} races; search on the first {train.Count} " +
                          $"({train.First().Date} .. {train.Last().Date}), judged on the last {test.Count} ({test.First().Date} .. {test.Last().Date}) ──\n");
        if (beforeMarket) Console.WriteLine("AGF and the odds left empty (a run made before they are published); \"vs AGF alone\" is still the real AGF.\n");

        var luck = test.Select(r => Math.Min(3.0, r.Horses.Count) / r.Horses.Count).ToArray();
        Console.WriteLine($"{"motor (TOPSIS)",-52} {"train",7} {"test",7} {"test gain vs luck (95%)",26} {"vs AGF alone",22} {"winner 1st",11}");

        var agfTest = Hits(test, [("agf.percent", true)]).Top3;
        foreach (var (name, keys) in Handmade)
        {
            if (keys.Any(k => races.All(r => r.Horses.All(h => !h.Facts.ContainsKey(k.TrimEnd('!')))))) continue; // file lacks a fact
            var motor = keys.Select(k => k.EndsWith('!') ? (k[..^1], false) : (k, DirectionOf(k))).ToList();
            var tr = Hits(train, motor, beforeMarket);
            var te = Hits(test, motor, beforeMarket);
            Console.WriteLine(Line(name, tr.Top3, te.Top3, luck, agfTest, te.First));
        }

        // Greedy search: the first pick is rank 1 (heaviest), and so on. Each step adds the criterion that lifts the older
        // races most; the result is then looked at on the newer ones.
        Console.WriteLine("\nGreedy search (criteria added one by one, in this order = their rank):");
        var chosen = new List<(string, bool)>();
        for (int step = 1; step <= 7; step++)
        {
            (string, bool) best = default;
            double bestHits = -1;
            foreach (var candidate in Pool.Where(p => chosen.All(c => c.Item1 != p.Key)))
            {
                var h = Hits(train, [.. chosen, (candidate.Key, candidate.Higher)], beforeMarket).Top3.Average();
                if (h > bestHits) { bestHits = h; best = (candidate.Key, candidate.Higher); }
            }
            chosen.Add(best);
            var te = Hits(test, chosen, beforeMarket);
            Console.WriteLine(Line($"+ {best.Item1} ({(best.Item2 ? "high" : "low")})  [{step}]",
                Hits(train, chosen, beforeMarket).Top3, te.Top3, luck, agfTest, te.First));
        }
    }

    private static string Line(string name, double[] train, double[] test, double[] luck, double[] agf, double[] first)
    {
        var rng = new Random(99);
        var gain = test.Zip(luck, (h, l) => h - l).ToArray();
        var diff = test.Zip(agf, (h, a) => h - a).ToArray();
        string Range(double[] x)
        {
            var b = Enumerable.Range(0, 1000).Select(_ => Enumerable.Range(0, x.Length).Average(_ => x[rng.Next(x.Length)])).Order().ToArray();
            return $"{x.Average() * 100,+5:F1} ({b[25] * 100,+5:F1}..{b[974] * 100,+5:F1})";
        }
        return $"{name,-52} {train.Average(),7:P1} {test.Average(),7:P1} {Range(gain),26} {Range(diff),22} {first.Average(),11:P1}";
    }

    private static bool DirectionOf(string key) => Pool.First(p => p.Key == key).Higher;

    // Per race, with TOPSIS and the Engine as it is: the share of the real top three found, and whether the horse
    // put first won (what the app counts as "bildi").
    private static (double[] Top3, double[] First) Hits(
        List<FactsRace> races, IReadOnlyList<(string Key, bool Higher)> motor, bool beforeMarket = false)
    {
        var criteria = motor.Select((m, i) => new CriterionDef(m.Key, i, m.Higher ? "Benefit" : "Cost")).ToList();
        var result = new double[races.Count];
        var first = new double[races.Count];
        for (int i = 0; i < races.Count; i++)
        {
            var r = races[i];
            var run = new RunCase(r.RaceId, r.RaceId, criteria,
                r.Horses.Select(h => new HorseRow(h.Id, h.Pos, false,
                    motor.Select(m => !(beforeMarket && Market.Contains(m.Key)) && h.Facts.TryGetValue(m.Key, out var v) ? (double?)v : null).ToArray())).ToList());
            // The Engine needs two criteria; a motor of one is just the horses sorted by that column (a missing value last).
            var order = motor.Count == 1
                ? run.Horses
                    .OrderByDescending(h => h.Values[0] is null || (!motor[0].Higher && h.Values[0] == 0)
                        ? double.NegativeInfinity
                        : motor[0].Higher ? h.Values[0]!.Value : -h.Values[0]!.Value)
                    .ThenBy(h => h.Id, StringComparer.Ordinal)
                    .Select(h => h.Id).ToList()
                : Strategies.Order(run, topsis: true);
            var actual = r.Horses.Where(h => h.Pos is >= 1 and <= 3).Select(h => h.Id).ToHashSet();
            result[i] = order.Take(3).Count(actual.Contains) / 3.0;
            first[i] = r.Horses.Any(h => h.Pos == 1 && h.Id == order[0]) ? 1 : 0;
        }
        return (result, first);
    }

    private static List<FactsRace> Load(string path)
    {
        var list = new List<FactsRace>();
        foreach (var line in File.ReadLines(path))
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var horses = root.GetProperty("horses").EnumerateArray()
                .Where(h => !h.GetProperty("scratched").GetBoolean())
                .Select(h => new FactsHorse(
                    h.GetProperty("id").GetString()!,
                    h.GetProperty("pos").ValueKind == JsonValueKind.Number ? h.GetProperty("pos").GetInt32() : 0,
                    h.GetProperty("facts").EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetDouble())))
                .ToList();

            var finishers = horses.Where(h => h.Pos >= 1).OrderBy(h => h.Pos).ToList();
            if (horses.Count >= 4 && finishers.Count >= 3 && finishers[0].Pos == 1)
                list.Add(new FactsRace(root.GetProperty("raceId").GetString()!, root.GetProperty("date").GetString()!, horses));
        }
        return list;
    }
}
