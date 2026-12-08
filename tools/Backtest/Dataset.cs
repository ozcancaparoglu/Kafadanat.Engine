using System.Text.Json;

namespace Backtest;

// One stored prediction run joined with what the race really did. Built outside the repo from the
// Prediction and RaceData databases (no user ids): see README.md.
public sealed record RunCase(
    string RunId,
    string RaceId,
    IReadOnlyList<CriterionDef> Criteria,
    IReadOnlyList<HorseRow> Horses);

public sealed record CriterionDef(string Key, int Rank, string Direction);

// Pos: official finish position, 0 or null = did not finish / unknown.
public sealed record HorseRow(string Id, int? Pos, bool Scratched, double?[] Values);

public static class Dataset
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static List<RunCase> Load(string path) =>
        JsonSerializer.Deserialize<List<RunCase>>(File.ReadAllText(path), Json)
        ?? throw new InvalidDataException("Empty dataset");

    // The same motor on the same race run twice says the same thing; count it once.
    public static List<RunCase> Dedupe(IEnumerable<RunCase> runs) =>
        runs.GroupBy(r => r.RaceId + "|" + string.Join(",", r.Criteria.Select(c => $"{c.Key}:{c.Rank}:{c.Direction}")))
            .Select(g => g.First())
            .ToList();
}
