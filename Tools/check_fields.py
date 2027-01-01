"""Validate the campaign designs with the Python standard library. Run --sync after editing the JSON."""
import argparse
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PREVIEWS = ROOT / 'Prototypes' / 'Campaign'
SHEET = PREVIEWS / 'Campaign-Fields-FA.html'
DATA = ROOT / 'Content' / 'Campaign-Fields.json'
MAP = PREVIEWS / 'Campaign-Map-FA.html'


def adjacent(cell):
    col, row = ord(cell[0]), int(cell[1:])
    for dc, dr in ((-1, 0), (1, 0), (0, -1), (0, 1)):
        yield chr(col + dc) + str(row + dr)


def reachable(start, floor):
    reached = {start}
    frontier = [start]
    for current in frontier:
        for nxt in adjacent(current):
            if nxt in floor and nxt not in reached:
                frontier.append(nxt)
                reached.add(nxt)
    return reached


def validate(data):
    html = MAP.read_text(encoding="utf-8-sig")
    stages = json.JSONDecoder().raw_decode(html.split('const stages = ', 1)[1])[0]
    by_id = {s['id']: s for s in stages}
    boards = data['fields']
    assert len(boards) == len(by_id) == len(stages)
    assert {b['id'] for b in boards} == set(by_id)
    assert len({b['layout'] for b in boards}) == len(boards)
    assert len({b['decision'] for b in boards}) == len(boards)
    signatures = set()
    for b in boards:
        key = b['id']
        stage = by_id[key]
        assert all(stage[k] == b[k] for k in ('title', 'task', 'goal', 'prev', 'diff')), key
        assert b['region'] == ['forest', 'village', 'fort', 'crypt'][stage['z']], key
        assert 0 < b['columns'] <= 26 and b['rows'] > 0, key
        grid = {chr(65 + x) + str(y) for x in range(b['columns']) for y in range(1, b['rows']+1)}
        seen, floor = set(), grid.copy()
        for kind, coords in b['tiles'].items():
            spec = data['tiles'][kind]
            assert len(coords) == len(set(coords)), (key, kind, "duplicate")
            assert not seen.intersection(coords), (key, kind, seen.intersection(coords))
            assert set(coords) <= grid, (key, kind, set(coords)-grid)
            seen.update(coords)
            if not spec['walkable']:
                floor.difference_update(coords)
        signature = (b['columns'], b['rows'], frozenset(floor))
        assert signature not in signatures, (key, "duplicate layout")
        signatures.add(signature)
        fire = set(b['tiles'].get('fire', []))
        effects = b.get('effects', {})
        assert set(effects) == fire.union(b['tiles'].get('spring', [])), (key, 'effects')
        for cell, effect in effects.items():
            assert effect['mode'] == 'fixed' and effect['amount'] > 0, (key, cell)
            if cell in fire:
                assert isinstance(effect['bypassShield'], bool), (key, cell)
            else:
                assert effect['uses'] == 1, (key, cell)
        starts = b['starts']
        assert len(starts) == len(set(starts)) == data['preview']['teamSize'], key
        assert set(starts) <= floor - fire, key
        assert b['initial'], key
        initial = {enemy['id'] for enemy in b['initial']}
        assert ('target' in b) == (stage['goal'] == 'حذف هدف مشخص'), key
        if 'target' in b:
            assert b['target'] in initial, key
        assert ('boss' in b) == (key in {'m5', 'm10'}), key
        if 'boss' in b:
            assert b['boss']['phases'] == (1 if key == 'm5' else 2), key
        hold = b.get('survival')
        assert bool(hold) == (stage['goal'] == 'بقا'), key
        enemies = list(b['initial'])
        if hold:
            assert len(enemies) <= hold['cap'], key
            last = 0
            for wave in hold['waves']:
                assert last < wave['time'] < hold['until'], key
                assert wave['enemies'], key
                last = wave['time']
                enemies.extend(wave['enemies'])
        assert len({e['id'] for e in enemies}) == len(enemies), key
        assert all(e['role'] in data['units'] and e['unit'] in data['units'] for e in enemies), key
        occupied = starts + [e['cell'] for e in enemies]
        assert len(set(occupied)) == len(occupied), (key, 'overlapping spawns')
        assert set(occupied) <= floor-fire, (key, set(occupied)-(floor-fire))
        # Terrain connectivity is independent of temporary blocking by living enemies.
        for start in starts:
            missing = floor - reachable(start, floor)
            assert not missing, (key, start, 'isolated floor', sorted(missing))
            safe = reachable(start, floor-fire)
            assert set(occupied) <= safe, (key, start, 'fire required', set(occupied)-safe)
            open_moves = set(adjacent(start)) & (floor-set(occupied)-fire)
            assert open_moves, (key, start, 'no first step')
        if b.get('study'):
            assert (PREVIEWS / b['study']).is_file()
        print(f"{key:>3}  {b['columns']:2} x {b['rows']:2}  {len(floor):3} floor  {len(enemies):2} enemies")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--sync', action='store_true', help='refresh the embedded offline copy in the preview')
    args = parser.parse_args()
    data = json.loads(DATA.read_text(encoding='utf-8-sig'))
    validate(data)
    source = SHEET.read_text(encoding='utf-8')
    marker = '<script id="catalog" type="application/json">'
    before, tail = source.split(marker, 1)
    old, after = tail.split('</script>', 1)
    if args.sync:
        packed = json.dumps(data, ensure_ascii=False, separators=(',', ':')).replace('<', r'\u003c')
        SHEET.write_text(before + marker + packed + '</script>' + after, encoding='utf-8')
    else:
        assert json.loads(old) == data, 'Stale embedded data. Run with --sync.'
    print('Layout checks passed. Offline preview in sync.')


if __name__ == '__main__':
    main()
