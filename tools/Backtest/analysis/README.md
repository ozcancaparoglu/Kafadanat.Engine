# Exploratory analysis (Python, numpy only)

Throwaway-quality scripts behind the findings in the backtest work. Data is production data and stays out of git:
`BACKTEST_DATA=<dir>` with `rich.jsonl` (races with a result, every fact of every horse, plus raw TJK columns) and
`all.jsonl` (every race that has an AGF fact, results or not), both exported read-only from the RaceData database.

- `model.py`: a logistic model on within-race standardised features, with and without AGF/odds (train on the older
  60 % of the races, judge on the newer 40 %).
- `agf.py`: how much of AGF the other facts explain (log share, within race) and whether an AGF rebuilt from them
  ranks as well as the real one.
- `agf_big.py`: the same, learning AGF from every race before the test period, not just the races with results.

Run from this directory: `BACKTEST_DATA=/path python3 -I agf_big.py`.
- `ablate.py`, `ablate2.py`: what start number, equipment and distance add (to the AGF model; each field alone; a
  criterion's strength by distance). `ablate2.py` needs `ablate.py` in the same directory.
- `export_form.py`: scores every race with a form-score model trained on the races before the test period (for the `--combos` run).
- `train_form_score.py`: trains the production Form Skoru model on all races with an AGF fact and writes the weights file
  and the parity fixture used by RaceData's tests (`BACKTEST_DATA=<dir> python3 -I train_form_score.py model.json fixture.json <version>`).
