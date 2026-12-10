# Backtest

Runs the Engine's algorithms on stored prediction runs and compares them with the real finishing order.

```bash
dotnet run --project tools/Backtest -- <dataset.json> [--all-runs]
```

New algorithms go into `Strategies.cs`; every strategy sees the same runs. The same motor on the same race counts
once unless `--all-runs` is given. A race needs three real finishers and a winner to be judged.

## Dataset (kept outside git: it is production data)

A JSON array of `{ runId, raceId, criteria: [{key, rank, direction}], horses: [{id, pos, scratched, values: []}] }`.
Build it read-only from the cluster, without user ids:

1. Prediction DB: `id, race_id, card` of `prediction_runs where score is not null`
   (`card.alternatives[i]` is the horse id, `card.matrix[i]` its values in criteria order).
2. RaceData DB: `race_horses.id, finish_position, is_scratched` for those race ids.
3. Join on the horse id. Use `finish_position`, not `results_confirmed_at_utc`: races before 2026-12-03 have
   positions but no official flag. Races before 2026-11-08 have no positions in RaceData at all: take those from
   `rich.jsonl` (`analysis/backfill_results.py`), which has the same horse ids.

## Reading the numbers

- *top3 hits/3*: how many of the real top three the predicted top three contained (the goal).
- *winner in top3 / first*, *avg winner rank*: where the real winner landed.
- *random (luck)* is the expected value if horses were picked blindly; a strategy must clearly beat it.
- With ~200 races, differences under a few points are noise.
