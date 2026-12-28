using System.Text.Json;
using Domain;

namespace Backtest;

// A two-stage method: a first motor on the whole field gives a shortlist (its TOPSIS top 3, plus any horse whose S+ and
// S- are within GapLimit and whose TOPSIS % is above MinPercent), then a second motor orders the shortlist to name the
// 1st and the 2nd. Compared with the first motor's own order of the shortlist, a reversed second motor, luck, and the
// second motor on the whole field. Fixed motors, no search, so every race is judged (and each half of the period, to
// see whether a difference holds). The motors mirror the app's OccanNight and Galop as of 2026-12-28: change them here.
// --percent-rule [N] swaps the gap rule for a plain one: top 3 plus every horse whose TOPSIS % is above N (default 45).
//
//   dotnet run --project tools/Backtest -- <races.jsonl> --two-stage [--percent-rule [N]]   (races.jsonl: analysis/prepare_races.py)
public static class TwoStage
{
    sealed record H(string Id, int Pos, Dictionary<string, double> F);
    sealed record R(string Id, string Date, List<H> Horses);
    record struct C(string Key, bool High);

    const double GapLimit = 0.05, MinPercent = 40, DefaultPercentRule = 45;

    // which horses beyond the top 3 join the shortlist; set by Run
    static Func<TopsisAlternativeScore, bool> joins = s => Math.Abs(s.SPlus - s.SMinus) < GapLimit && s.Percent > MinPercent;

    static readonly C[] OccanNight = [new("horse.form_score", true), new("horse.last6_6", false), new("jockey.win_rate_1", true)];
    static readonly C[] Galop = [new("training.400m", false), new("horse.handicap", true)];
    static readonly C[] GalopReversed = [new("horse.handicap", true), new("training.400m", false)];

    sealed class Tally(string name)
    {
        public string Name = name; public double Won, Top2, ExactPair, AnyPair, WinnerInTwo; public int N;
        public void Add(IReadOnlyList<string> picks, string winner, string second)
        {
            N++;
            var a = picks.ElementAtOrDefault(0); var b = picks.ElementAtOrDefault(1);
            if (a == winner) Won++;
            if (a == winner || a == second) Top2++;
            if (a == winner && b == second) ExactPair++;
            if ((a == winner && b == second) || (a == second && b == winner)) AnyPair++;
            if (a == winner || b == winner) WinnerInTwo++;
        }
        public void AddLuck(int k, bool winnerIn, bool secondIn)
        {
            // expected values when the shortlist is ordered blindly
            N++;
            if (winnerIn) { Won += 1.0 / k; WinnerInTwo += Math.Min(2.0, k) / k; }
            if (winnerIn) Top2 += 1.0 / k; if (secondIn) Top2 += 1.0 / k;
            if (winnerIn && secondIn && k >= 2) { ExactPair += 1.0 / (k * (k - 1)); AnyPair += 2.0 / (k * (k - 1)); }
        }
        public override string ToString() =>
            $"{Name,-44} {Won / N,9:P1} {Top2 / N,10:P1} {WinnerInTwo / N,12:P1} {ExactPair / N,10:P1} {AnyPair / N,10:P1}";
    }

    public static int Run(string path, string[] args)
    {
        var at = Array.IndexOf(args, "--percent-rule");
        if (at >= 0)
        {
            var limit = at + 1 < args.Length && double.TryParse(args[at + 1], System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : DefaultPercentRule;
            joins = s => s.Percent > limit;
            Console.WriteLine($"shortlist rule: TOPSIS top 3 plus every horse above {limit} %");
        }
        else Console.WriteLine($"shortlist rule: TOPSIS top 3 plus |S+ - S-| < {GapLimit} and TOPSIS % > {MinPercent}");
        var races = File.ReadLines(path).Select(Parse).OrderBy(r => r.Date).ThenBy(r => r.Id).ToList();
        foreach (var (label, part) in new[] { ("all races", races), ("first half", races.Take(races.Count / 2).ToList()), ("second half", races.Skip(races.Count / 2).ToList()) })
            Report(label, part);
        return 0;
    }

    static void Report(string label, List<R> races)
    {
        var t = new[] { new Tally("Galop on the shortlist (the method)"), new Tally("OccanNight's 1st, then Galop's order"), new Tally("OccanNight's 1st, Galop on the rest only"), new Tally("OccanNight's own order of the shortlist"),
                        new Tally("Galop reversed (Handikap first) on shortlist"), new Tally("luck inside the shortlist"),
                        new Tally("Galop on the whole field"), new Tally("luck on the whole field") };
        int differ = 0, winnerIn = 0, pairIn = 0, winnerTop3 = 0, extraRaces = 0, winnerExtra = 0, extraHorses = 0, noTraining = 0, horses = 0; var sizes = new Dictionary<int, int>();
        foreach (var r in races)
        {
            var winner = r.Horses.First(h => h.Pos == 1).Id;
            var second = r.Horses.FirstOrDefault(h => h.Pos == 2)?.Id ?? "";
            var stage1 = Topsis(r.Horses, OccanNight);
            var shortlist = stage1.Take(3).Select(s => s.AlternativeId)
                .Concat(stage1.Skip(3).Where(joins).Select(s => s.AlternativeId)).ToList();
            sizes[shortlist.Count] = sizes.GetValueOrDefault(shortlist.Count) + 1;
            var sl = r.Horses.Where(h => shortlist.Contains(h.Id)).ToList();
            bool wIn = shortlist.Contains(winner), sIn = shortlist.Contains(second);
            if (stage1.Take(3).Any(s => s.AlternativeId == winner)) winnerTop3++;
            if (shortlist.Count > 3) { extraRaces++; extraHorses += shortlist.Count - 3; if (shortlist.Skip(3).Contains(winner)) winnerExtra++; }
            if (wIn) winnerIn++; if (wIn && sIn) pairIn++;
            horses += sl.Count; noTraining += sl.Count(h => !h.F.ContainsKey("training.400m"));

            var galopOrder = Topsis(sl, Galop).Select(s => s.AlternativeId).ToList();
            t[0].Add(galopOrder, winner, second);
            // OccanNight keeps its 1st; Galop picks the 2nd from the rest of the shortlist
            t[1].Add(galopOrder.Where(id => id != shortlist[0]).Prepend(shortlist[0]).ToList(), winner, second);
            // as in the app: Galop run only on the shortlist without OccanNight's 1st
            var rest = Topsis(sl.Where(h => h.Id != shortlist[0]).ToList(), Galop).Select(s => s.AlternativeId).ToList();
            t[2].Add(rest.Prepend(shortlist[0]).ToList(), winner, second);
            if (rest[0] != t1Second(galopOrder, shortlist[0])) differ++;
            t[3].Add(shortlist, winner, second);
            t[4].Add(Topsis(sl, GalopReversed).Select(s => s.AlternativeId).ToList(), winner, second);
            t[5].AddLuck(shortlist.Count, wIn, sIn);
            t[6].Add(Topsis(r.Horses, Galop).Select(s => s.AlternativeId).ToList(), winner, second);
            t[7].AddLuck(r.Horses.Count, true, second != "");
        }
        Console.WriteLine($"\n── {label}: {races.Count} races ({races[0].Date}..{races[^1].Date}) ──");
        Console.WriteLine($"shortlist size: {string.Join(", ", sizes.OrderBy(x => x.Key).Select(x => $"{x.Key} horses {x.Value * 100.0 / races.Count:F0}%"))}");
        Console.WriteLine($"winner in the shortlist {winnerIn * 100.0 / races.Count:F1}%, 1st and 2nd both in it {pairIn * 100.0 / races.Count:F1}%; shortlisted horses without 400m training: {noTraining * 100.0 / horses:F1}%");
        Console.WriteLine($"winner in OccanNight top 3 alone {winnerTop3 * 100.0 / races.Count:F1}%; the shortlist rule added {extraHorses} horses in {extraRaces} races, and {winnerExtra} of them won ({(extraHorses == 0 ? 0 : winnerExtra * 100.0 / extraHorses):F1}% of the added horses)");
        Console.WriteLine($"{"stage 2",-44} {"1st won",9} {"1st in 2",10} {"winner in 2",12} {"exact 1-2",10} {"1-2 any",10}");
        foreach (var x in t) Console.WriteLine(x);
        Console.WriteLine($"the two hybrid versions pick a different 2nd in {differ} of {races.Count} races");
    }

    static string t1Second(List<string> galopOrder, string first) => galopOrder.First(id => id != first);

    static IReadOnlyList<TopsisAlternativeScore> Topsis(List<H> horses, C[] motor)
    {
        var crit = motor.Select((m, i) => new CriterionDef(m.Key, i, m.High ? "Benefit" : "Cost")).ToList();
        var rows = horses.Select(h => new HorseRow(h.Id, h.Pos, false, motor.Select(m => h.F.TryGetValue(m.Key, out var v) ? (double?)v : null).ToArray())).ToList();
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
