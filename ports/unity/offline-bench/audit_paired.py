"""Audit swapped-roster offline matches; no dependency on Unity's renderer.

A side win is counted only if the core was destroyed. Timeout decisions are
reported separately. Hero associations are not causal hero balance estimates.
"""
import argparse
import collections
import csv
import json
import math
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


def summarize_matchup(rows, first, second):
    """Controlled comparison: every other role stays identical between teams.

    The two-sided sign test uses decisive *paired* seeds, not games as
    independent samples. Split pairs and timeouts are reported, not hidden.
    """
    if not first or not second or first == second:
        raise ValueError("Two distinct hero IDs required")
    aggregate = summarize(rows)
    by_seed = collections.defaultdict(list)
    for row in rows:
        by_seed[int(row["seed"])].append(row)
    wins = collections.Counter()
    outcomes = collections.Counter()
    for seed, pair in by_seed.items():
        choices = []
        for row in pair:
            blue, red = [row[k].split("|") for k in ("blue_roster", "red_roster")]
            diff = [(a, b) for a, b in zip(blue, red) if a != b]
            if len(diff) != 1 or set(diff[0]) != {first, second}:
                raise ValueError(f"Uncontrolled roster difference for seed {seed}")
            if row["timeout"] == "1":
                choices.append(None)
            else:
                choice = diff[0][int(row["winner"])]
                wins[choice] += 1
                choices.append(choice)
        if None in choices:
            outcomes["timeout_pair"] += 1
        elif choices[0] == choices[1]:
            outcomes[choices[0] + "_won_both"] += 1
        else:
            outcomes["split"] += 1
    a = outcomes[first + "_won_both"]
    b = outcomes[second + "_won_both"]
    decisive = a + b
    p_value = min(1.0, 2 * sum(math.comb(decisive, k) for k in range(min(a, b) + 1)) / 2**decisive) if decisive else 1.0
    return {
        "matches": aggregate["matches"], "pairs": aggregate["pairs"],
        "timeouts": aggregate["timeouts"], "core_wins": aggregate["core_wins"],
        "variant_wins": {first: wins[first], second: wins[second]},
        "paired_outcomes": dict(outcomes), "decisive_pairs": decisive,
        "paired_sign_test_two_sided_p": round(p_value, 6),
        "interpretation": "Conditional on the tested bot policies and roster pool; not human player balance."
    }


def side_events(rows, streams):
    """Match events by seed AND leg. Reject partial or mixed logs."""
    expected = {(int(r["seed"]), int(r["pair_leg"])): r for r in rows}
    if not expected or len(expected) != len(rows):
        raise ValueError("Empty or duplicate match key")
    first = ("blue", "red", "simultaneous", "absent")
    objectives = {"first_tower": dict.fromkeys(first, 0),
                  "first_spirit": dict.fromkeys(("blue", "red", "absent"), 0),
                  "all_spirits": {"blue": 0, "red": 0},
                  "all_lords": {"blue": 0, "red": 0}}
    for stream in streams:
        for line in stream:
            if not line.startswith("SIDE_AUDIT "):
                continue
            fields = line.split()[1:]
            event = {k: int(v) for k, v in (f.split("=") for f in fields)}
            if len(fields) != 8 or set(event) != {"seed","leg","first","spirit","s0","s1","b0","b1"}:
                raise ValueError("Invalid side counters")
            key = event["seed"], event["leg"]
            if key not in expected:
                raise ValueError(f"Unknown or duplicate side counters for {key}")
            row = expected.pop(key)
            tower, spirit = event["first"], event["spirit"]
            n_towers = int(row["towers"])
            if (tower not in (-1, 0, 1, 2) or (tower == -1) != (n_towers == 0)
                    or (tower == 2 and n_towers < 2)):
                raise ValueError(f"Invalid first tower for {key}")
            n_spirits = int(row["spirits"])
            if (spirit not in (-1, 0, 1) or (spirit == -1) != (n_spirits == 0)
                    or (spirit != -1 and not event[f"s{spirit}"])):
                raise ValueError(f"Invalid first spirit for {key}")
            objectives["first_tower"][first[tower]] += 1
            objectives["first_spirit"][first[spirit]] += 1
            for name, prefix, total in (("all_spirits", "s", n_spirits), ("all_lords", "b", int(row["guardian_kills"]))):
                a, b = event[prefix+"0"], event[prefix+"1"]
                if min(a, b) < 0 or a+b != total:
                    raise ValueError(f"Inconsistent {name} for {key}")
                objectives[name]["blue"] += a
                objectives[name]["red"] += b
    if expected:
        raise ValueError(f"Missing counters for {len(expected)} matches")
    return objectives


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path, nargs="+")
    parser.add_argument("--matchup", help="Controlled pair of hero IDs A:B")
    parser.add_argument("--events", nargs="+", type=Path, help="Paired stderr logs with RUBEZH_SIDE_AUDIT=1")
    args = parser.parse_args()
    rows = []
    for path in args.csv:
        with path.open(newline="") as stream:
            rows.extend(csv.DictReader(stream))
    if args.matchup:
        parts = args.matchup.split(":")
        if len(parts) != 2:
            parser.error("--matchup expects A:B")
        result = summarize_matchup(rows, *parts)
    else:
        result = summarize(rows)
    if args.events:
        result["side_events"] = side_events(rows, (path.read_text().splitlines() for path in args.events))
    print(json.dumps(result, indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
