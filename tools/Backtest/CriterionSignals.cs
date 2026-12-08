namespace Backtest;

// Each criterion on its own: rank the horses of a race by that one column only and see how many of the real top three
// it finds. Both directions are tried whatever the users chose, so the data says which way a criterion really points.
// A column with ties is scored by the expected hits of a random order inside the tie, and a missing value counts as
// the worst, as in the Engine.
public static class CriterionSignals
{
    private sealed record RaceColumn(string RaceId, int Field, double?[] Values, bool[] InTop3, int RealFinishers, double?[] FinishPos);

    public static void Report(IReadOnlyList<RunCase> scored, IReadOnlyList<RunCase> allRuns, int minRaces = 8)
    {
        // One column per (key, race): the same race gives the same values whatever motor asked for it.
        var columns = new Dictionary<string, Dictionary<string, RaceColumn>>();
        foreach (var run in scored)
        {
            var actual = run.Horses.Where(h => !h.Scratched && h.Pos is >= 1).OrderBy(h => h.Pos).ToList();
            var top3 = actual.Take(3).Select(h => h.Id).ToHashSet();
            for (int j = 0; j < run.Criteria.Count; j++)
            {
                string key = run.Criteria[j].Key;
                if (!columns.TryGetValue(key, out var byRace)) columns[key] = byRace = new();
                if (byRace.ContainsKey(run.RaceId)) continue;
                int col = j;
                byRace[run.RaceId] = new RaceColumn(
                    run.RaceId, run.Horses.Count,
                    run.Horses.Select(h => h.Values[col]).ToArray(),
                    run.Horses.Select(h => top3.Contains(h.Id)).ToArray(),
                    actual.Count,
                    run.Horses.Select(h => h.Pos is >= 1 && !h.Scratched ? (double?)h.Pos : null).ToArray());
            }
        }

        Print(columns.ToDictionary(k => k.Key, k => k.Value.Values.ToList()), allRuns, minRaces,
            $"{columns.Count} criteria, {scored.Count} races (races the users ran)");
    }

    // Every race with positions in RaceData and every catalog fact of its horses, whether or not anyone ran a motor on it.
    public static void ReportFacts(string factsPath, IReadOnlyList<RunCase> usedRuns, int minRaces = 30)
    {
        var columns = new Dictionary<string, List<RaceColumn>>();
        int raceCount = 0;
        foreach (var line in File.ReadLines(factsPath))
        {
            using var doc = System.Text.Json.JsonDocument.Parse(line);
            var root = doc.RootElement;
            var horses = root.GetProperty("horses").EnumerateArray()
                .Where(h => !h.GetProperty("scratched").GetBoolean())
                .Select(h => (
                    Pos: h.GetProperty("pos").ValueKind == System.Text.Json.JsonValueKind.Number ? h.GetProperty("pos").GetInt32() : 0,
                    Facts: h.GetProperty("facts").EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetDouble())))
                .ToList();

            var finishers = horses.Where(h => h.Pos >= 1).OrderBy(h => h.Pos).ToList();
            if (horses.Count < 4 || finishers.Count < 3 || finishers[0].Pos != 1) continue;
            raceCount++;

            var inTop3 = horses.Select(h => h.Pos is >= 1 and <= 3).ToArray();
            string raceId = root.GetProperty("raceId").GetString()!;
            foreach (var key in horses.SelectMany(h => h.Facts.Keys).Distinct())
            {
                if (!columns.TryGetValue(key, out var list)) columns[key] = list = new();
                list.Add(new RaceColumn(raceId, horses.Count,
                    horses.Select(h => h.Facts.TryGetValue(key, out var v) ? (double?)v : null).ToArray(),
                    inTop3, finishers.Count, horses.Select(h => h.Pos >= 1 ? (double?)h.Pos : null).ToArray()));
            }
        }

        Print(columns, usedRuns, minRaces, $"{columns.Count} catalog facts, {raceCount} races with a result (scratched horses left out)");
    }

    private static void Print(Dictionary<string, List<RaceColumn>> columns, IReadOnlyList<RunCase> allRuns, int minRaces, string what)
    {
        // What users chose for each key (every stored run, not deduplicated).
        var chosen = allRuns.SelectMany(r => r.Criteria)
            .GroupBy(c => c.Key)
            .ToDictionary(g => g.Key, g => (Benefit: g.Count(c => c.Direction == "Benefit"), Cost: g.Count(c => c.Direction != "Benefit")));

        Console.WriteLine($"\n── Each criterion alone: {what} ──");
        Console.WriteLine("top3 = share of the real top three found (luck = the 'luck' column); gain = top3 minus luck, with a 95% range.");
        Console.WriteLine("'users' = how often the criterion was chosen as Benefit/Cost in stored runs. Both directions are shown for every criterion.\n");
        Console.WriteLine($"{"criterion",-26} {"races",5} {"filled",7} {"dir",-7} {"top3",6} {"luck",6} {"gain (95% range)",24} {"users B/C",10}");

        var rng = new Random(2026);
        var lines = new List<(double Gain, string Text)>();
        foreach (var (key, columnRaces) in columns.OrderBy(k => k.Key))
        {
            var races = columnRaces.Where(r => r.RealFinishers >= 3).ToList();
            if (races.Count < minRaces) continue;
            double filled = races.Average(r => r.Values.Count(v => v is not null) / (double)r.Field);
            chosen.TryGetValue(key, out var use);

            foreach (var benefit in new[] { true, false })
            {
                var hits = races.Select(r => ExpectedTop3Hits(r, benefit) / 3.0).ToArray();
                var luck = races.Select(r => Math.Min(3.0, r.Field) / r.Field).ToArray();
                var gains = hits.Zip(luck, (h, l) => h - l).ToArray();
                var boot = Enumerable.Range(0, 1000)
                    .Select(_ => Enumerable.Range(0, gains.Length).Average(_ => gains[rng.Next(gains.Length)]))
                    .Order().ToArray();
                double gain = gains.Average();
                lines.Add((gain, $"{key,-26} {races.Count,5} {filled,7:P0} {(benefit ? "high" : "low"),-7} {hits.Average(),6:P1} {luck.Average(),6:P1} " +
                                 $"{gain * 100,+7:F1} pts ({boot[25] * 100,+5:F1} .. {boot[974] * 100,+5:F1}) {$"{use.Benefit}/{use.Cost}",10}"));
            }
        }

        foreach (var (_, text) in lines.OrderByDescending(l => l.Gain)) Console.WriteLine(text);
    }

    // The horses with the best value first ("high" = bigger is better). A missing value, and 0 when lower is better
    // (a did-not-finish), sorts last. Ties: expected hits of a random order inside the group that straddles place 3.
    private static double ExpectedTop3Hits(RaceColumn r, bool higherIsBetter)
    {
        int n = r.Field;
        var order = Enumerable.Range(0, n)
            .Select(i => (i, v: Effective(r.Values[i], higherIsBetter)))
            .OrderByDescending(x => x.v)
            .ToList();

        int slots = Math.Min(3, n);
        double hits = 0;
        int taken = 0;
        int p = 0;
        while (p < n && taken < slots)
        {
            int q = p;
            while (q < n && order[q].v == order[p].v) q++;
            var group = order.Skip(p).Take(q - p).ToList();
            int room = slots - taken;
            int hitsInGroup = group.Count(x => r.InTop3[x.i]);
            hits += group.Count <= room ? hitsInGroup : hitsInGroup * (double)room / group.Count;
            taken += Math.Min(room, group.Count);
            p = q;
        }
        return hits;
    }

    // Larger = better, whatever the direction; missing = worst.
    private static double Effective(double? v, bool higherIsBetter) =>
        v is null ? double.NegativeInfinity
        : higherIsBetter ? v.Value
        : v.Value == 0 ? double.NegativeInfinity : -v.Value;
}
