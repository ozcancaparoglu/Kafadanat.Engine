"""Writes races.jsonl for the Backtest's --search and --two-stage from all.jsonl (export_races.sql).

Usage: BACKTEST_DATA=<dir with all.jsonl> python3 -I prepare_races.py <RaceData form-score-model.json>

Keeps the races with a result (4+ runners, 3+ finishers, a winner) and fixes two things in the stored facts:

- Last six. Until RaceData #38 (deployed 2026-12-27, in effect from the 06:00 crawl of 2026-12-28) the slots were filled
  from the left, so a horse with three runs had them in slots 1..3 and no horse.last6_6. TJK's string is oldest first;
  the catalog reads slot 6 as the last race. For races before 2026-12-28 the slots are moved right so that the highest
  filled slot becomes slot 6 (a last race that was a non-runner, a trailing "-", cannot be told apart then and ends up
  one slot too far right). Later races were stored right-aligned and are left as they are.
- Form Skoru. Stored since 2026-12-09. For a horse without it, it is computed with the model file given, as RaceData does
  (on the facts as stored, i.e. the old slots for the old races, which is what model v1 was trained on). A stored value
  is kept as it is: it is what a motor really saw, even where the field or the facts changed after it was computed.
"""
import json, os, sys
import numpy as np

S = os.environ.get('BACKTEST_DATA', '.') + '/'
RIGHT_ALIGNED_FROM = '2026-12-28'

model = json.load(open(sys.argv[1]))
keys = [f['key'] for f in model['features']]
w = np.array([f['weight'] for f in model['features']])
wm = np.array([f['missingWeight'] for f in model['features']])


def is_missing(k, v):
    return v is None or (v == 0 and (k.startswith('horse.last6') or k == 'kgs.days'))


def form_shares(facts):
    n = len(facts)
    z = np.zeros((n, len(keys)))
    miss = np.zeros((n, len(keys)))
    for j, k in enumerate(keys):
        v = np.array([np.nan if is_missing(k, f.get(k)) else f[k] for f in facts], float)
        ok = ~np.isnan(v)
        miss[:, j] = ~ok
        if ok.sum() >= 2 and v[ok].std() > 1e-9:
            z[ok, j] = (v[ok] - v[ok].mean()) / v[ok].std()
    s = z @ w + miss @ wm
    e = np.exp(s - s.max())
    return 100 * e / e.sum()


def right_align(f):
    slots = {int(k.rsplit('_', 1)[1]): v for k, v in f.items() if k.startswith('horse.last6_')}
    if not slots or max(slots) == 6:
        return f
    shift = 6 - max(slots)
    out = {k: v for k, v in f.items() if not k.startswith('horse.last6_')}
    out.update({f'horse.last6_{i + shift}': v for i, v in slots.items()})
    return out


written = moved = computed = 0
with open(S + 'races.jsonl', 'w') as out:
    for line in open(S + 'all.jsonl'):
        r = json.loads(line)
        hs = [h for h in r['horses'] if not h['scratched']]
        fin = sorted(h['pos'] for h in hs if h['pos'] and h['pos'] >= 1)
        if len(hs) < 4 or len(fin) < 3 or fin[0] != 1:
            continue
        facts = [{k: float(v) for k, v in h['facts'].items()} for h in hs]
        shares = form_shares(facts)
        horses = []
        for h, f, share in zip(hs, facts, shares):
            if 'horse.form_score' not in f:
                f['horse.form_score'] = float(share)
                computed += 1
            if r['date'] < RIGHT_ALIGNED_FROM:
                g = right_align(f)
                moved += g is not f
                f = g
            horses.append({'id': h['id'], 'pos': h['pos'] or 0, 'scratched': False, 'facts': f})
        out.write(json.dumps({'raceId': r['raceId'], 'date': r['date'], 'horses': horses}) + '\n')
        written += 1

print(f'{written} races written to {S}races.jsonl; last six moved right for {moved} horses; Form Skoru computed for {computed}')
