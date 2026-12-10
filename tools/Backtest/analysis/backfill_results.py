"""Fills the finish positions RaceData does not have (races before the results import, 8 Nov 2026) from TJK's public
result sheets and writes rich.jsonl, so the other scripts judge on every race since July instead of the last month.

Usage: BACKTEST_DATA=<dir with all.jsonl from export_races.sql> python3 -I backfill_results.py [--verify]

Reads the same page RaceData's results import reads (GunlukYarisSonuclari, one page per city and day) with the same
rules: the number after the name is the horse number, "S" is the finish position, "Koşmaz" is a horse that did not run.
Pages are kept in <dir>/tjk_results/, so a later run only downloads what is new. Nothing is written to RaceData.

A race is left out of rich.jsonl when it has no winner on the sheet, or when it was first imported after its post time
(its facts are then not what a user could have seen before the race). Positions RaceData already has are kept as they
are; --verify also downloads the sheets of those days and reports any difference.
"""
import json, os, re, sys, time
import urllib.parse, urllib.request
from html.parser import HTMLParser

S = os.environ.get('BACKTEST_DATA', '.') + '/'
CACHE = S + 'tjk_results/'
URL = 'https://www.tjk.org/TR/YarisSever/Info/Sehir/GunlukYarisSonuclari?'
# TJK answers slowly or not at all to non-browser agents (the same header RaceData's crawler sends).
HEADERS = {'User-Agent': 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36',
           'Accept-Language': 'tr-TR,tr;q=0.9'}
HORSE_NO = re.compile(r'\((\d+)\)')


class Sheet(HTMLParser):
    """Rows of every race on a result page: {tjkRaceId: {horseNo: (pos or None, scratched)}}."""

    def __init__(self, html):
        super().__init__(convert_charrefs=True)
        self.race_ids = set(re.findall(r'id="anc(\d+)"', html))
        self.races, self.race, self.row, self.cell = {}, None, None, None
        self.feed(html)

    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if a.get('id') in self.race_ids:  # the block of one race; its rows follow until the next block
            self.race = self.races.setdefault(a['id'], {})
        elif tag == 'tr' and self.race is not None:
            self.row = {'text': ''}
        elif tag == 'td' and self.row is not None:
            self.cell = next((c for c in ('AtAdi', 'SONUCNO') if 'GunlukYarisSonuclari-' + c in (a.get('class') or '')), '')

    def handle_data(self, data):
        if self.row is not None:
            self.row['text'] += data
            if self.cell:
                self.row[self.cell] = self.row.get(self.cell, '') + data

    def handle_endtag(self, tag):
        if tag == 'td':
            self.cell = None
        elif tag == 'tr' and self.row is not None:
            row, self.row = self.row, None
            no = HORSE_NO.search(row.get('AtAdi', ''))
            if not no:
                return
            s = ' '.join(row.get('SONUCNO', '').split())
            scratched = 'Ç' in s or 'çekildi' in s.lower() or 'koşmaz' in row['text'].lower()
            self.race[int(no.group(1))] = (int(s) if s.isdigit() and int(s) > 0 and not scratched else None, scratched)


def page(date, city_id, city):
    path = f'{CACHE}{date}_{city_id}.html'
    if not os.path.exists(path):
        y, m, d = date.split('-')
        query = urllib.parse.urlencode({'SehirId': city_id, 'QueryParameter_Tarih': f'{d}/{m}/{y}', 'SehirAdi': city, 'Era': 'today'})
        for attempt in range(4):
            try:
                with urllib.request.urlopen(urllib.request.Request(URL + query, headers=HEADERS), timeout=60) as resp:
                    body = resp.read()
                break
            except OSError:
                if attempt == 3:
                    raise
                time.sleep(2 * (attempt + 1))
        with open(path, 'wb') as f:
            f.write(body)
        time.sleep(0.5)  # one request at a time, with a pause: this is somebody else's site
    return Sheet(open(path, encoding='utf-8', errors='replace').read()).races


def main():
    verify = '--verify' in sys.argv
    os.makedirs(CACHE, exist_ok=True)
    races = [json.loads(line) for line in open(S + 'all.jsonl', encoding='utf-8')]
    today = time.strftime('%Y-%m-%d')

    def known(r):
        return any(h['pos'] == 1 for h in r['horses'])

    days = {}  # (date, tjkCityId) -> bare city name ("Ankara  (83. Y.G.)" -> "Ankara"), for the days that need a sheet
    for r in races:
        if r['date'] < today and (verify or not known(r)):
            days[(r['date'], r['tjkCityId'])] = r['city'].split('(')[0].strip()
    sheets = {}
    for i, ((date, city_id), city) in enumerate(sorted(days.items()), 1):
        sheets[(date, city_id)] = page(date, city_id, city)
        if i % 50 == 0:
            print(f'{i}/{len(days)} pages', flush=True)

    out = open(S + 'rich.jsonl', 'w', encoding='utf-8')
    kept = filled = late = no_result = differ = compared = 0
    for r in races:
        sheet = sheets.get((r['date'], r['tjkCityId']), {}).get(r['tjkRaceId'], {})
        from_sheet = not known(r)
        if not from_sheet:
            for h in r['horses']:
                if h['no'] in sheet and (h['pos'] is not None or h['scratched']):
                    compared += 1
                    differ += sheet[h['no']] != (h['pos'], h['scratched'])
        elif any(pos == 1 for pos, _ in sheet.values()):
            for h in r['horses']:
                # a horse that is not on the sheet did not run
                h['pos'], h['scratched'] = sheet.get(h['no'], (None, True))
        else:
            no_result += 1
            continue
        if not r['postTime'] or r['importedAt'][:19] >= r['postTime'][:19]:  # both in the session's zone, to the second
            late += 1
            continue
        out.write(json.dumps(r, ensure_ascii=False) + '\n')
        kept += 1
        filled += from_sheet
    out.close()
    print(f'{len(races)} races in all.jsonl: {kept} written to rich.jsonl ({filled} with positions from the sheets), '
          f'{no_result} without a result, {late} imported after their post time')
    if verify:
        print(f'verify: {compared} horses RaceData already had a result for, {differ} differ from the sheet')


main()
