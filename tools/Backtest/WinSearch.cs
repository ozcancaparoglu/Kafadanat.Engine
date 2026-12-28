using System.Text.Json;
using Domain;

namespace Backtest;

// Searches for the motor, in one stage or two, that names the winner most often: references, a greedy single motor (each
// step adds the criterion that finds the winner most often on the older races, half a point more when the winner is in the
// top 2), and two-stage designs (a first motor's shortlist, a second motor searched on the shortlist only). Searched on the
// older 60 %, judged on the newer 40 %, with the gain over Form Skoru alone and a paired bootstrap range.
//
//   dotnet run --project tools/Backtest -- <races.jsonl> --win [--market] [--quick]
//
// --market keeps AGF and the odds (race day); --quick prints only the reference motors.
public static class WinSearch
{
    sealed record H(string Id, int Pos, Dictionary<string, double> F);
    sealed record R(string Id, string Date, List<H> Horses);
    public record struct C(string Key, bool High) { public override string ToString() => $"{Key} ({(High ? "high" : "low")})"; }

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
    static bool market;

    static readonly C[] FormAlone = [new("horse.form_score", true)];
    static readonly C[] OccanNight = [new("horse.form_score", true), new("horse.last6_6", false), new("jockey.win_rate_1", true)];
    static readonly C[] Galop = [new("training.400m", false), new("horse.handicap", true)];

    public static int Run(string path, bool withMarket, bool quick)
    {
        market = withMarket;
        var races = File.ReadLines(path).Select(Parse).Where(r => r.Horses.Any(h => h.Pos == 1)).OrderBy(r => r.Date).ThenBy(r => r.Id).ToList();
        int cut = (int)(races.Count * 0.6);
        var train = races.Take(cut).ToList(); var test = races.Skip(cut).ToList();
        Console.WriteLine($"{races.Count} races; search on {train.Count} ({train[0].Date}..{train[^1].Date}), judged on {test.Count} ({test[0].Date}..{test[^1].Date}); {(market ? "AGF and odds kept (race day)" : "AGF and odds empty (the evening before)")}");
        Console.WriteLine($"luck: 1st won {test.Average(r => 1.0 / r.Horses.Count):P1}, winner in the top 2 {test.Average(r => 2.0 / r.Horses.Count):P1}\n");
        Console.WriteLine($"{"motor",-96} {"train 1st",9} {"test 1st",8} {"winner in 2",11}  {"vs Form Skoru (95%)",24}");

        var baseFirst = test.Select(r => Won(Order(r.Horses, FormAlone))(r) ? 1.0 : 0).ToArray();
        void Print(string name, Func<R, List<string>> pick)
        {
            var tr = train.Average(r => Won(pick(r))(r) ? 1.0 : 0);
            var te = test.Select(r => pick(r)).ToList();
            var first = test.Select((r, i) => Won(te[i])(r) ? 1.0 : 0).ToArray();
            var in2 = test.Select((r, i) => te[i].Take(2).Contains(r.Horses.First(h => h.Pos == 1).Id) ? 1.0 : 0).Average();
            var d = first.Zip(baseFirst, (a, b) => a - b).ToArray(); var rng = new Random(7);
            var boot = Enumerable.Range(0, 2000).Select(_ => Enumerable.Range(0, d.Length).Average(_ => d[rng.Next(d.Length)])).Order().ToArray();
            Console.WriteLine($"{name,-96} {tr,9:P1} {first.Average(),8:P1} {in2,11:P1}  {$"{d.Average() * 100:+0.0;-0.0} ({boot[50] * 100:+0.0;-0.0}..{boot[1949] * 100:+0.0;-0.0})",24}");
        }

        Print("Form Skoru alone", r => Order(r.Horses, FormAlone));
        Print("OccanNight", r => Order(r.Horses, OccanNight));
        if (market) Print("AGF alone", r => Order(r.Horses, [new("agf.percent", true)]));
        Print("Form Skoru > handicap (high)", r => Order(r.Horses, [new("horse.form_score", true), new("horse.handicap", true)]));
        Print("Form Skoru > age (low)", r => Order(r.Horses, [new("horse.form_score", true), new("horse.age", false)]));
        if (market) foreach (var (n, m) in new (string, C[])[] {
            ("AGF > odds (low)", [new("agf.percent", true), new("gny.odds", false)]),
            ("AGF > Form Skoru", [new("agf.percent", true), new("horse.form_score", true)]),
            ("Form Skoru > AGF", [new("horse.form_score", true), new("agf.percent", true)]),
            ("AGF > handicap (high)", [new("agf.percent", true), new("horse.handicap", true)]) })
            Print(n, r => Order(r.Horses, m));
        if (quick) return 0;

        var pool = Catalog.Where(k => market || !Market.Contains(k)).SelectMany(k => new[] { new C(k, true), new C(k, false) }).ToList();

        // 1) one motor, greedy for the winner
        Console.WriteLine("\n1) One motor, greedy for the winner:");
        var single = Greedy(train, pool, [], r => r.Horses, 5, (m, i) => Print($"   +{i}: {string.Join(" > ", m)}", r => Order(r.Horses, m)));

        // 2) two stages: a first motor's shortlist, a second motor searched on the shortlist only
        Console.WriteLine("\n2) Two stages: a first motor's shortlist, a second motor searched on the shortlist only:");
        foreach (var (s1Name, s1) in new[] { ("Form Skoru", FormAlone), ("OccanNight", OccanNight) })
        foreach (var (kName, k) in new (string, Func<IReadOnlyList<TopsisAlternativeScore>, int>)[] { ("top 2", _ => 2), ("top 3", _ => 3), ("top 4", _ => 4), ("top 3 + above 45 %", t => Math.Max(3, t.Count(x => x.Percent > 45))) })
        {
            List<H> Short(R r) { var t = Topsis(r.Horses, s1); var n = Math.Min(k(t), t.Count); var ids = t.Take(n).Select(x => x.AlternativeId).ToHashSet(); return r.Horses.Where(h => ids.Contains(h.Id)).ToList(); }
            var cache = races.ToDictionary(r => r.Id, Short);
            var inList = test.Average(r => cache[r.Id].Any(h => h.Pos == 1) ? 1.0 : 0);
            Console.WriteLine($"   {s1Name} {kName}: winner in the shortlist {inList:P1}");
            Greedy(train, pool, [], r => cache[r.Id], 3, (m, i) => Print($"      second motor +{i}: {string.Join(" > ", m)}", r => Order(cache[r.Id], m)));
        }
        return 0;
    }

    static List<C> Greedy(List<R> train, List<C> pool, List<C> start, Func<R, List<H>> horses, int steps, Action<List<C>, int> report)
    {
        var chosen = new List<C>(start);
        for (int s = 1; s <= steps; s++)
        {
            C best = default; double bs = -1;
            foreach (var c in pool.Where(p => chosen.All(x => x.Key != p.Key)))
            {
                List<C> m = [.. chosen, c];
                var sc = train.Average(r => { var o = Order(horses(r), m); var w = r.Horses.First(h => h.Pos == 1).Id; return (o[0] == w ? 1.0 : 0) + 0.5 * (o.Take(2).Contains(w) ? 1 : 0); });
                if (sc > bs) { bs = sc; best = c; }
            }
            chosen.Add(best); report([.. chosen], s);
        }
        return chosen;
    }

    static Func<R, bool> Won(List<string> order) => r => order.Count > 0 && r.Horses.Any(h => h.Pos == 1 && h.Id == order[0]);

    static List<string> Order(List<H> horses, IReadOnlyList<C> motor) => Topsis(horses, motor).Select(t => t.AlternativeId).ToList();

    static IReadOnlyList<TopsisAlternativeScore> Topsis(List<H> horses, IReadOnlyList<C> motor)
    {
        if (motor.Count == 1)
        {
            // one criterion: TOPSIS closeness is the horse's place between the field's worst and best value (missing = worst)
            var m = motor[0];
            double? V(H h) => (market || !Market.Contains(m.Key)) && h.F.TryGetValue(m.Key, out var v) && !(v == 0 && !m.High) ? (m.High ? v : -v) : null;
            var vals = horses.Select(V).Where(v => v is not null).Select(v => v!.Value).ToList();
            double lo = vals.Count > 0 ? vals.Min() : 0, hi = vals.Count > 0 ? vals.Max() : 0;
            return horses.Select(h => (h.Id, c: V(h) is { } x && hi > lo ? (x - lo) / (hi - lo) : 0.0))
                .OrderByDescending(x => x.c).ThenBy(x => x.Id, StringComparer.Ordinal)
                .Select((x, i) => new TopsisAlternativeScore(x.Id, i + 1, 1 - x.c, x.c, x.c, x.c * 100)).ToList();
        }
        var crit = motor.Select((m, i) => new CriterionDef(m.Key, i, m.High ? "Benefit" : "Cost")).ToList();
        var rows = horses.Select(h => new HorseRow(h.Id, h.Pos, false,
            motor.Select(m => (market || !Market.Contains(m.Key)) && h.F.TryGetValue(m.Key, out var v) ? (double?)v : null).ToArray())).ToList();
        return Strategies.TopsisToday(new RunCase("x", "x", crit, rows));
    }

    static R Parse(string line)
    {
        using var d = JsonDocument.Parse(line); var root = d.RootElement;
        return new R(root.GetProperty("raceId").GetString()!, root.GetProperty("date").GetString()!,
            root.GetProperty("horses").EnumerateArray().Select(h => new H(h.GetProperty("id").GetString()!,
                h.GetProperty("pos").ValueKind == JsonValueKind.Number ? h.GetProperty("pos").GetInt32() : 0,
                h.GetProperty("facts").EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetDouble()))).ToList());
    }
}
