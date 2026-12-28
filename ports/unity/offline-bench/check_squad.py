"""Play Tactics III vs II on 40 development drafts, never opening the holdout."""
from concurrent.futures import ThreadPoolExecutor
import csv
import json
from pathlib import Path
import sys
import tactics3 as t
import train_selfplay as sp


def play(out, batch, side):
    ids = [seed for seed, _ in batch]
    ref = str(out / 'reference.json')
    result = sp.bench(out, ids, len(ids), True, RUBEZH_POLICY_A=ref, RUBEZH_POLICY_B=ref,
                      RUBEZH_SQUAD=side)
    rows = sp.parse(result.stdout, ids, len(ids))
    markers = [line.split()[1:] for line in result.stderr.splitlines() if line.startswith("SQUAD ")]
    sp.require(len(markers) == len(rows), "Squad policy missing")
    for i, (row, marker) in enumerate(zip(rows, markers)):
        seed, leg, team = map(int, marker)
        sp.require((seed, leg, team) == (ids[i//2], i % 2, (i % 2) ^ int(side == 'B')) and
                   list(sp.matchup(row)) == batch[i//2][1], "Wrong team or draft")
        row["squad_team"] = team
    return rows


def main(out):
    out.mkdir(exist_ok=False)
    t.prepare(out, t.config(831011, 100, b"[]"))
    deck = t.drafts(out, 831011, set())["regular"]
    sp.require(len(deck) == 40, "Expected 40 training drafts")
    jobs = [(deck[i:i+4], side) for i in range(0, len(deck), 4) for side in "AB"]
    with ThreadPoolExecutor(4) as pool:
        results = list(pool.map(lambda job: play(out, *job), jobs))
    scenarios = []
    for left, right in zip(results[::2], results[1::2]):
        sp.require(all(all(a[k] == b[k] for k in ('seed','pair_leg','blue_roster','red_roster'))
                       for a,b in zip(left,right)), "Unequal policy assignments")
        scenarios.extend((left[i:i+2],right[i:i+2]) for i in range(0,len(left),2))
    report = sp.evaluate(scenarios)
    with (out / 'matches.csv').open('w', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=results[0][0].keys())
        writer.writeheader()
        for batch in results:
            writer.writerows(batch)
    sp.write(out/'result.json', report)
    print(json.dumps(report, sort_keys=True))


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve())
