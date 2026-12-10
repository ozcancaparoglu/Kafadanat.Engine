-- all.jsonl for the analysis scripts: one JSON object per race that has an AGF fact, with every fact of every horse.
-- Read-only, RaceData database. The output is production data and stays out of git.
--
--   PGOPTIONS='-c default_transaction_read_only=on' psql -qAt -d kafadanat_racedata -f export_races.sql > $BACKTEST_DATA/all.jsonl
--
-- pos/scratched are what RaceData knows: empty for races before the results import existed (8 Nov 2026);
-- backfill_results.py fills those from TJK's result sheets and writes rich.jsonl.
SELECT json_build_object(
    'raceId', r.id,
    'date', r.race_date,
    'city', c.name,
    'tjkCityId', c.tjk_city_id,
    'tjkRaceId', r.tjk_race_id,
    'raceNo', r.race_no,
    'distance', r.distance_meters,
    'postTime', r.post_time,
    'importedAt', r.imported_on_utc,
    'horses', (
        SELECT json_agg(json_build_object(
            'id', h.id,
            'no', h.horse_no,
            'startNo', h.start_no,
            'pos', h.finish_position,
            'scratched', h.is_scratched,
            'equipment', h.equipment,
            'ageRaw', h.age_raw,
            'facts', COALESCE((SELECT jsonb_object_agg(f.criterion_key, f.value)
                               FROM horse_facts f WHERE f.race_horse_id = h.id), '{}'::jsonb))
            ORDER BY h.horse_no)
        FROM race_horses h WHERE h.race_id = r.id))
FROM races r
JOIN cities c ON c.id = r.city_id
WHERE EXISTS (
    SELECT 1 FROM race_horses h JOIN horse_facts f ON f.race_horse_id = h.id
    WHERE h.race_id = r.id AND f.criterion_key = 'agf.percent')
ORDER BY r.race_date, c.name, r.race_no;
