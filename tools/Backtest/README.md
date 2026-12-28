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

## Whole motors on every race (`--combos`)

```bash
dotnet run --project tools/Backtest -- <dataset.json> --combos <facts_form.jsonl> [--no-market]
```

Hand-made motors and a greedy search on every race with a result, searched on the older 60 % and judged on the newer
40 % (`analysis/export_form.py` writes the file; `analysis/README.md` says where the data comes from). `--no-market`
leaves AGF and the odds empty, as the Engine sees them in a run made before TJK publishes them around noon on race
day: a motor with nothing else to stand on drops to luck.

## The app's catalog and a two-stage method (`--search`, `--two-stage`)

```bash
BACKTEST_DATA=<dir> python3 -I analysis/prepare_races.py ../../../Kafadanat.RaceData/src/Application/Features/FormScore/form-score-model.json
dotnet run --project tools/Backtest -- <dir>/races.jsonl --search [--market]
dotnet run --project tools/Backtest -- <dir>/races.jsonl --two-stage [--percent-rule [N]]
dotnet run --project tools/Backtest -- <dir>/races.jsonl --win [--market] [--quick]
```

`prepare_races.py` turns `all.jsonl` (`analysis/export_races.sql`) into `races.jsonl`: races with a result, the last-six
slots right-aligned for races stored before RaceData #38, and Form Skoru on every horse.

- `--search`: only the 37 criteria the app offers, each in both directions; reference motors, every second criterion
  after the best lead, a greedy search and every order of its picks, searched on the older 60 % and judged on the newer
  40 %. Without `--market` AGF and the odds are empty (a run made the evening before).
- `--two-stage`: a first motor on the whole field gives a shortlist (TOPSIS top 3 plus horses with |S+ - S-| < 0.05 and
  TOPSIS % > 40), a second motor orders it for the 1st and the 2nd. The motors and the gap rule are constants at the top
  of `TwoStage.cs` (OccanNight and Galop as of 2026-12-28). With `--percent-rule [N]` the shortlist is the top 3 plus every horse
  above N % (default 45), without the S+/S- condition.
- `--win`: the motor, in one stage or two, that names the winner most often: references, a greedy single motor, and
  two-stage designs (Form Skoru's or OccanNight's top 2/3/4 or top 3 + above 45 %, then a second motor searched on the
  shortlist only), with the gain over Form Skoru alone and a paired bootstrap range. `--quick` prints only the references.

On 2026-12-28 (764 races, 8 Nov to 27 Dec): the evening before, Form Skoru led every motor and no second criterion moved
it beyond noise; on race day, AGF did. For the two-stage method, the shortlist held the winner in 61.9 % of races, and
Galop's 1st on it won 23.7 % against the first motor's own 1st at 24.6 % (luck inside the shortlist 18.7 %).
Keeping OccanNight's 1st and letting Galop pick the 2nd from the rest of the shortlist was best or tied on every
measure (exact 1-2 6.4 %, 1-2 in any order 11.9 %, against 5.4 % and 9.9 % for OccanNight's own order), within noise.
Running Galop on the whole shortlist and skipping the 1st, or only on the rest as in the app, picked a different 2nd in
25 of 764 races. With `--percent-rule 45` the shortlist held the winner in 62.7 % (gap rule 61.9 %), and the app's version
(Galop on the rest only) reached 6.7 % exact 1-2 and 12.0 % in any order (6.4 % and 11.9 %), within noise.
For the winner alone (`--win`), nothing beat Form Skoru the evening before (its 1st won 22.2 % of the newer 306 races,
luck 10.5 %; greedy motors and two-stage designs 19.9-22.5 %). On race day AGF did: 28.4 % alone, 28.8 % as
AGF > handicap (high), +6 points over Form Skoru (95 % range about +1.6..+11); a Form Skoru shortlist before AGF lost
winners and did worse. Stored AGF is the final value, so a run made at noon will do somewhat worse.
OccanNight's third criterion is the jockey's win rate (`jockey.win_rate_1`): the catalog calls the horse's, the jockey's
and the trainer's rate "Birincilik Yüzdesi" alike, so read the fact key of a motor, not its criterion names.

## Reading the numbers

- *top3 hits/3*: how many of the real top three the predicted top three contained (the goal).
- *winner in top3 / first*, *avg winner rank*: where the real winner landed. *winner 1st* in `--combos` is how often
  the horse the motor put first won, the number the app shows as "bildi".
- *random (luck)* is the expected value if horses were picked blindly; a strategy must clearly beat it.
- With ~200 races, differences under a few points are noise.
