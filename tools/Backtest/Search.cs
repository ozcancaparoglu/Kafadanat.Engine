using System.Text.Json;

namespace Backtest;

// A motor search over the app's whole criteria catalog (each criterion in both directions), with the Engine as production
// runs it (TOPSIS, ROC weights, missing = worst): reference motors, every second criterion after the best lead, a greedy
// search, and every order of the greedy picks. Searched on the older 60 % of races, judged on the newer 40 % it never saw.
// Unlike --combos it reads the file from analysis/prepare_races.py (last six right-aligned, Form Skoru on every horse).
//
//   dotnet run --project tools/Backtest -- <races.jsonl> --search [--market]
//
// --market keeps AGF and the odds (a run made on race day after TJK publishes them); without it they are empty, as in a
// run made the evening before. The app needs two criteria at least; with two, ROC gives 0.75 / 0.25.
public static class Search
{
    sealed record H(string Id, int Pos, Dictionary<string, double> F);
    sealed record R(string Id, string Date, List<H> Horses);
    record struct C(string Key, bool High);

    static readonly string[] Catalog =
    [
        "agf.percent", "gny.odds", "horse.weight", "horse.age", "horse.handicap", "s20.score", "horse.time_here", "horse.kalan_kosu",
        "kgs.days", "horse.win_rate_1", "horse.win_rate_2", "horse.win_rate_3", "horse.win_rate_4", "horse.win_rate_5", "horse.form_score",
        "horse.last6_6", "horse.last6_5", "horse.last6_4", "horse.last6_3", "horse.last6_2", "horse.last6_1",
        "training.200m", "training.400m", "training.600m", "training.800m", "training.1000m", "training.1200m",
        "jockey.win_rate_1", "jockey.win_rate_2", "jockey.win_rate_3", "jockey.win_rate_4", "jockey.win_rate_5",
        "trainer.win_rate_1", "trainer.win_rate_2", "trainer.win_rate_3", "trainer.win_rate_4", "trainer.win_rate_5",
    ];
    static readonly HashSet<string> Market = ["agf.percent", "gny.odds"];

    static readonly (string Name, C[] M)[] Reference =
    [
        ("OccanNight", [new("horse.form_score", true), new("horse.last6_6", false), new("jockey.win_rate_1", true)]),
        ("Galop (new)", [new("training.400m", false), new("horse.handicap", true)]),
        ("Occanc (shared)", [new("training.400m", false), new("horse.last6_6", false), new("jockey.win_rate_1", true),
            new("horse.weight", false), new("agf.percent", true), new("gny.odds", false)]),
        ("Form Skoru alone", [new("horse.form_score", true)]),
        ("AGF alone (race day only)", [new("agf.percent", true)]),
    ];

    public static int Run(string path, bool market)
    {
        var races = Load(path).OrderBy(r => r.Date).ThenBy(r => r.Id).ToList();
        int cut = (int)(races.Count * 0.6);
        var train = races.Take(cut).ToList(); var test = races.Skip(cut).ToList();
        Console.WriteLine($"{races.Count} races; search on {train.Count} ({train[0].Date}..{train[^1].Date}), judged on {test.Count} ({test[0].Date}..{test[^1].Date})");
        Console.WriteLine(market ? "AGF and odds as stored (a run made on race day, after noon)\n" : "AGF and odds empty (a run made the evening before)\n");
        var luck = test.Select(r => 3.0 / r.Horses.Count).ToArray();
        var luck1 = test.Select(r => 1.0 / r.Horses.Count).ToArray();
        Console.WriteLine($"{"motor",-70} {"train",6} {"test",6} {"test vs luck (95%)",22} {"1st won",8} {"1st luck",8}");
        Console.WriteLine($"{"(luck)",-70} {"",6} {luck.Average(),6:P1} {"",22} {"",8} {luck1.Average(),8:P1}");

        foreach (var (name, m) in Reference)
        {
            if (!market && m.All(c => Market.Contains(c.Key))) continue;
            Print(name, m, train, test, luck, market);
        }

        var pool = Catalog.Where(k => market || !Market.Contains(k)).SelectMany(k => new[] { new C(k, true), new C(k, false) }).ToList();
        var lead = market ? new C("agf.percent", true) : new C("horse.form_score", true);
        Console.WriteLine($"\nEvery second criterion after {Label(lead)} (sorted by the older races):");
        foreach (var x in pool.Where(p => p.Key != lead.Key)
                     .Select(c => (C: c, S: Score(train, [lead, c], market).Top3.Average())).OrderByDescending(x => x.S).Take(14))
            Print($"{Label(lead)} > {Label(x.C)}", [lead, x.C], train, test, luck, market);

        Console.WriteLine("\nGreedy (each step adds the criterion that lifts the older races most; order = rank):");
        var chosen = new List<C>(); var steps = new List<(List<C> M, double Train)>();
        for (int step = 1; step <= 6; step++)
        {
            C best = default; double bestScore = -1;
            foreach (var c in pool.Where(p => chosen.All(x => x.Key != p.Key)))
            {
                var s = Score(train, [.. chosen, c], market).Top3.Average();
                if (s > bestScore) { bestScore = s; best = c; }
            }
            chosen.Add(best); steps.Add(([.. chosen], bestScore));
            Print($"+ {Label(best)}  [{step}]", chosen, train, test, luck, market);
        }

        Console.WriteLine("\nEvery order of the greedy picks (best on the older races):");
        foreach (var k in new[] { 3, 4, 5 })
        {
            var set = steps[k - 1].M;
            var best = Permutations(set).Select(p => (P: p, S: Score(train, p, market).Top3.Average())).MaxBy(x => x.S);
            Print($"{k}: " + string.Join(" > ", best.P.Select(Label)), best.P, train, test, luck, market);
        }
        return 0;
    }

    static string Label(C c) => $"{c.Key} ({(c.High ? "high" : "low")})";

    static void Print(string name, IReadOnlyList<C> m, List<R> train, List<R> test, double[] luck, bool market)
    {
        var tr = Score(train, m, market); var te = Score(test, m, market);
        var gain = te.Top3.Zip(luck, (h, l) => h - l).ToArray();
        var rng = new Random(7);
        var boot = Enumerable.Range(0, 1000).Select(_ => Enumerable.Range(0, gain.Length).Average(_ => gain[rng.Next(gain.Length)])).Order().ToArray();
        Console.WriteLine($"{name,-70} {tr.Top3.Average(),6:P1} {te.Top3.Average(),6:P1} {$"{gain.Average() * 100:+0.0;-0.0} ({boot[25] * 100:+0.0;-0.0}..{boot[974] * 100:+0.0;-0.0})",22} {te.First.Average(),8:P1}");
    }

    static (double[] Top3, double[] First) Score(List<R> races, IReadOnlyList<C> motor, bool market)
    {
        var crit = motor.Select((m, i) => new CriterionDef(m.Key, i, m.High ? "Benefit" : "Cost")).ToList();
        var top3 = new double[races.Count]; var first = new double[races.Count];
        for (int i = 0; i < races.Count; i++)
        {
            var r = races[i];
            var rows = r.Horses.Select(h => new HorseRow(h.Id, h.Pos, false,
                motor.Select(m => (market || !Market.Contains(m.Key)) && h.F.TryGetValue(m.Key, out var v) ? (double?)v : null).ToArray())).ToList();
            IReadOnlyList<string> order;
            if (motor.Count == 1)
                order = rows.OrderByDescending(h => h.Values[0] is null || (!motor[0].High && h.Values[0] == 0) ? double.NegativeInfinity
                        : motor[0].High ? h.Values[0]!.Value : -h.Values[0]!.Value).ThenBy(h => h.Id, StringComparer.Ordinal).Select(h => h.Id).ToList();
            else order = Strategies.Order(new RunCase(r.Id, r.Id, crit, rows), topsis: true);
            var actual = r.Horses.Where(h => h.Pos is >= 1 and <= 3).Select(h => h.Id).ToHashSet();
            top3[i] = order.Take(3).Count(actual.Contains) / 3.0;
            first[i] = r.Horses.Any(h => h.Pos == 1 && h.Id == order[0]) ? 1 : 0;
        }
        return (top3, first);
    }

    static IEnumerable<List<C>> Permutations(List<C> items)
    {
        if (items.Count <= 1) { yield return [.. items]; yield break; }
        for (int i = 0; i < items.Count; i++)
            foreach (var rest in Permutations([.. items.Take(i), .. items.Skip(i + 1)]))
                yield return [items[i], .. rest];
    }

    static List<R> Load(string path) => File.ReadLines(path).Select(line =>
    {
        using var d = JsonDocument.Parse(line); var root = d.RootElement;
        return new R(root.GetProperty("raceId").GetString()!, root.GetProperty("date").GetString()!,
            root.GetProperty("horses").EnumerateArray().Select(h => new H(h.GetProperty("id").GetString()!,
                h.GetProperty("pos").ValueKind == JsonValueKind.Number ? h.GetProperty("pos").GetInt32() : 0,
                h.GetProperty("facts").EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetDouble()))).ToList());
    }).ToList();
}
