"""Audit swapped-roster offline matches; no dependency on Unity's renderer.

A side win is counted only if the core was destroyed. Timeout decisions are
reported separately. Hero associations are not causal hero balance estimates.
"""
import argparse
import collections
import csv
import json
import statistics
from pathlib import Path


def summarize(rows):
    by_seed = collections.defaultdict(list)
    for row in rows:
        by_seed[int(row["seed"])].append(row)
    if not by_seed:
        raise ValueError("No paired matches")
    side = collections.Counter()
    pair_outcomes = collections.Counter()
    heroes = collections.defaultdict(collections.Counter)
    durations = []
    for seed, pair in by_seed.items():
        if len(pair) != 2 or {x["pair_leg"] for x in pair} != {"0", "1"}:
            raise ValueError(f"Expected two distinct legs for seed {seed}")
        a, b = sorted(pair, key=lambda x: x["pair_leg"])
        if (a["blue_roster"], a["red_roster"]) != (b["red_roster"], b["blue_roster"]):
            raise ValueError(f"Roster swap mismatch for seed {seed}")
        winners = []
        for r in (a, b):
            blue, red = (r[key].split("|") for key in ("blue_roster", "red_roster"))
            if any(len(x) != 5 or len(set(x)) != 5 or "" in x for x in (blue, red)):
                raise ValueError(f"Invalid roster in seed {seed}")
            winner, timeout = int(r["winner"]), int(r["timeout"])
            if winner not in (-1, 0, 1) or timeout not in (0, 1) or (not timeout and winner == -1):
                raise ValueError(f"Invalid result in seed {seed}")
            duration = float(r["duration_s"])
            if not 0 < duration <= 1800:
                raise ValueError(f"Invalid duration in seed {seed}")
            durations.append(duration)
            outcome = "timeout" if timeout else ("blue" if winner == 0 else "red")
            side[outcome] += 1
            winners.append(outcome)
            if timeout:
                continue
            for color, own, other in (("blue", blue, red), ("red", red, blue)):
                for hero in set(own) - set(other):
                    heroes[hero]["games"] += 1
                    heroes[hero]["won"] += color == outcome
        if "timeout" in winners:
            pair_outcomes["timeout_pair"] += 1
        elif winners[0] == winners[1]:
            pair_outcomes[f"{winners[0]}_won_both"] += 1
        else:
            pair_outcomes["same_roster_won_both"] += 1
    return {
        "matches": len(rows),
        "pairs": len(by_seed),
        "core_wins": side["blue"] + side["red"],
        "blue_core_wins": side["blue"],
        "red_core_wins": side["red"],
        "timeouts": side["timeout"],
        "median_duration_s": round(statistics.median(durations), 2),
        "pair_outcomes": dict(pair_outcomes),
        "hero_associations_non_mirror_only": {k: dict(v) for k, v in sorted(heroes.items())},
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path, nargs="+")
    args = parser.parse_args()
    rows = []
    for path in args.csv:
        with path.open(newline="") as stream:
            rows.extend(csv.DictReader(stream))
    print(json.dumps(summarize(rows), indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
