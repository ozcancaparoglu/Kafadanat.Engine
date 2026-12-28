"""Trains the Form Skoru model (see Docs/feature-plan-form-score.md) and writes the weights file plus a parity fixture.

Usage: BACKTEST_DATA=<dir with all.jsonl and rich.jsonl> python3 -I train_form_score.py <out_model.json> <out_fixture.json> [version]

The model predicts a horse's within-race share of AGF (log, centred per race) from the other catalog facts. AGF and the
odds are the target / excluded, never inputs. Results are not used.

Last six: until RaceData #38 (in effect from 2026-12-28) the slots were stored filled from the left; the catalog reads
slot 6 as the last race. Races before RIGHT_ALIGNED_FROM are moved right as prepare_races.py does, so the model learns
the slots as RaceData stores them now (model v1 was trained on the old order; v2 is the first on the new one). The C# calculator (RaceData,
Application/Features/FormScore) must reproduce `score()` below; the fixture carries the expected shares.
"""
import json, os, sys
import numpy as np

S = os.environ.get('BACKTEST_DATA', '.') + '/'
MARKET = {'agf.percent', 'gny.odds'}
EXCLUDED = {'training.1000m', 'training.1200m', 'training.1400m', 'training.200m', 'training.2200m',
            'horse.form_score'}  # the score itself is a fact since 9 Dec 2026: never its own input
RIDGE = 5.0
RIGHT_ALIGNED_FROM = '2026-12-28'


def right_align(f):
    slots = {int(k.rsplit('_', 1)[1]): v for k, v in f.items() if k.startswith('horse.last6_')}
    if not slots or max(slots) == 6:
        return f
    shift = 6 - max(slots)
    out = {k: v for k, v in f.items() if not k.startswith('horse.last6_')}
    out.update({f'horse.last6_{i + shift}': v for i, v in slots.items()})
    return out


def races(path):
    for line in open(path):
        r = json.loads(line)
        hs = [h for h in r['horses'] if not h['scratched']]
        if r['date'] < RIGHT_ALIGNED_FROM:
            for h in hs:
                h['facts'] = right_align(h['facts'])
        if len(hs) >= 4:
            yield r, hs


def is_missing(key, v):
    return v is None or (v == 0 and (key.startswith('horse.last6') or key == 'kgs.days'))


def columns(keys, facts_per_horse):
    """z-score inside the race (0 for a missing value or no spread) and the 0/1 'missing' indicator, per feature."""
    n = len(facts_per_horse)
    z = np.zeros((n, len(keys)))
    miss = np.zeros((n, len(keys)))
    for j, k in enumerate(keys):
        v = np.array([np.nan if is_missing(k, f.get(k)) else f[k] for f in facts_per_horse], float)
        ok = ~np.isnan(v)
        miss[:, j] = (~ok).astype(float)
        if ok.sum() >= 2 and v[ok].std() > 1e-9:
            z[ok, j] = (v[ok] - v[ok].mean()) / v[ok].std()
    return z, miss


def score(model, facts_per_horse):
    keys = [f['key'] for f in model['features']]
    z, miss = columns(keys, facts_per_horse)
    w = np.array([f['weight'] for f in model['features']])
    wm = np.array([f['missingWeight'] for f in model['features']])
    s = z @ w + miss @ wm
    e = np.exp(s - s.max())
    return 100 * e / e.sum()


def main():
    out_model, out_fixture = sys.argv[1], sys.argv[2]
    version = int(sys.argv[3]) if len(sys.argv) > 3 else 1
    data = list(races(S + 'all.jsonl'))
    cover = {}
    total = 0
    for _, hs in data:
        for h in hs:
            total += 1
            for k in h['facts']:
                cover[k] = cover.get(k, 0) + 1
    keys = sorted(k for k in cover if cover[k] / total > 0.2 and k not in MARKET and k not in EXCLUDED)

    rows, targets = [], []
    for r, hs in data:
        a = np.array([h['facts'].get('agf.percent', np.nan) for h in hs], float)
        ok = ~np.isnan(a) & (a > 0)
        if ok.sum() < 3:
            continue
        z, miss = columns(keys, [h['facts'] for h in hs])
        lv = np.log(a[ok])
        rows.append(np.hstack([z[ok], miss[ok]]))
        targets.append(lv - lv.mean())
    A, t = np.vstack(rows), np.concatenate(targets)
    w = np.linalg.solve(A.T @ A + RIDGE * np.eye(A.shape[1]), A.T @ t)
    n = len(keys)
    dates = sorted(r['date'] for r, _ in data)
    model = {
        'version': version,
        'ridgeLambda': RIDGE,
        'trainedOn': {'races': len(rows), 'horses': int(len(t)), 'from': dates[0], 'to': dates[-1]},
        'features': [{'key': k, 'weight': round(float(w[i]), 6), 'missingWeight': round(float(w[n + i]), 6)} for i, k in enumerate(keys)],
    }
    json.dump(model, open(out_model, 'w'), indent=1)

    # Parity fixture: the 14 newest races with a result, facts of the model's features only.
    rich = [(r, hs) for r, hs in races(S + 'rich.jsonl')]
    rich.sort(key=lambda x: x[0]['date'])
    fixture = []
    for r, hs in rich[-14:]:
        facts = [{k: v for k, v in h['facts'].items() if k in set(keys)} for h in hs]
        fixture.append({'raceId': r['raceId'], 'horses': facts, 'expectedShares': [float(x) for x in score(model, facts)]})
    json.dump(fixture, open(out_fixture, 'w'))
    print(f'version {version}: {len(rows)} races, {len(t)} horses, {n} features; fixture of {len(fixture)} races')


main()
