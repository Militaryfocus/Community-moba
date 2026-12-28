"""One offline paired experiment. The only variable is the optional team screen."""
import argparse
import csv
import hashlib
import io
import json
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import train_selfplay as sp

MARKER = re.compile(r'^SCREEN seed=(\d+) leg=([01]) team=([01]) avoid=(\d+) protect=(\d+)$', re.M)


def plan(out, seed, count, history):
    known = {sp.matchup(r) for r in csv.DictReader(history.read_text().splitlines())}
    sp.require(len(known) >= 273, 'Incomplete exclusion list')
    seen = known | {roster for _, roster in sp.preview(out, seed)}
    preview = sp.bench(out, seed, 1, True, RUBEZH_SELFPLAY_PREVIEW="1", RUBEZH_EXPERIMENT_BAN="1")
    rows = list(csv.DictReader(io.StringIO(preview.stdout)))
    sp.require([int(r["seed"]) for r in rows] == sp.seeds(seed, 4096), 'Bad draft preview')
    picks = []
    for row in rows:
        teams = sp.matchup(row)
        if teams in seen:
            continue
        sp.require(row['ban'] != 'none' and all(row['ban'] not in t.split('|') for t in teams), 'Bad ban')
        seen.add(teams)
        picks.append(dict(seed=int(row['seed']), ban=row['ban'], teams=teams))
        if len(picks) == count:
            return picks
    raise ValueError('Insufficient fresh drafts')


def play(out, batch, reverse):
    ids = [row['seed'] for row in batch]
    policy = str(out / 'reference.json')
    result = sp.bench(out, ids, len(ids), True, RUBEZH_POLICY_A=policy, RUBEZH_POLICY_B=policy,
                      RUBEZH_EXPERIMENT_BAN="1", RUBEZH_SCREEN="AB"[reverse])
    rows = sp.parse(result.stdout, ids, len(batch))
    actual = MARKER.findall(result.stderr)
    sp.require([(int(s), int(leg), int(team)) for s,leg,team,_,_ in actual] ==
               [(s, leg, leg ^ reverse) for s in ids for leg in range(2)], 'Screen assigned to wrong side')
    for i, row in enumerate(rows):
        sp.require(sp.matchup(row) == batch[i//2]['teams'], 'Undeclared draft')
        row.update(avoid=int(actual[i][3]), protect=int(actual[i][4]), reverse=reverse, ban=batch[i//2]['ban'])
    return rows


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out', required=True, type=Path)
    parser.add_argument('--seed', type=int, default=1300027031)
    parser.add_argument('--scenarios', type=int, default=40)
    parser.add_argument('--workers', type=int, default=2)
    parser.add_argument('--history', type=Path, default=sp.HERE/'combat-history.csv')
    args = parser.parse_args()
    sp.require(1 <= args.workers <= 8 and 1 <= args.scenarios <= 128 and
               0 <= args.seed < 2_000_000_000, 'Invalid limits')
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    reference = json.loads((sp.DATA/'bot.json').read_text())['self_play_combat']
    sp.require(reference['schema'] == 2 and reference == sp.model(reference['weights']), 'Expected combat policy')
    sp.write(out/'reference.json', reference)
    subprocess.run([sys.executable, sp.UNITY/'adapt_upgrades.py', sp.DATA/'upgrades.json',
                    out/'upgrades.json'], check=True)
    drafts = plan(out, args.seed, args.scenarios, args.history)
    digest = lambda p: hashlib.sha256(p.read_bytes()).hexdigest()
    sp.write(out/'plan.json', dict(drafts=drafts, model=digest(out/'reference.json'),
                                  history=digest(args.history), bench=digest(sp.BENCH)))
    jobs = [(drafts[i:i+4], rev) for i in range(0,len(drafts),4) for rev in (0,1)]
    with ThreadPoolExecutor(args.workers) as pool:
        results = list(pool.map(lambda job: play(out, *job), jobs))
    scenarios = []
    for x,y in zip(results[::2], results[1::2]):
        sp.require(all(all(a[k] == b[k] for k in ('seed','pair_leg','blue_roster','red_roster'))
                       for a,b in zip(x,y)), 'Unequal policy assignments')
        scenarios.extend((x[i:i+2],y[i:i+2]) for i in range(0,len(x),2))
    report = sp.evaluate(scenarios)
    games = [row for batch in results for row in batch]
    with (out/'matches.csv').open('w', newline='') as file:
        w = csv.DictWriter(file, fieldnames=games[0].keys())
        w.writeheader()
        w.writerows(games)
    report.update(changed_rank_games=sum(r['protect']>0 for r in games),
                  avoided_entry_games=sum(r['avoid']>0 for r in games))
    sp.write(out/'result.json', report)
    print(json.dumps(report, sort_keys=True))


if __name__ == '__main__':
    main()
