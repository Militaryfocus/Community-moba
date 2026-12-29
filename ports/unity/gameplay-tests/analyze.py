"""BAL-01..06. Run with Python 3 and a complete, unordered matrix JSONL."""
import argparse
import collections
import json
import math
import random


def quantiles(xs):
    xs = sorted(xs)
    return {f"p{q}": xs[(len(xs)*q+99)//100-1] for q in (10, 50, 90, 95)} if xs else {}


def sample(groups):
    rng = random.Random(51000)
    estimates = sorted(sum(rng.choices(groups, k=len(groups))) / len(groups) for _ in range(10000))
    return [estimates[249], estimates[9749]]


def deficit(a, b):
    if max(a, b) == 0:
        return "missing"
    if a == b:
        return "equal"
    delta = abs(a-b)*100
    return next((label for cutoff, label in ((5, "<5"), (10, "5-10"), (20, "10-20"))
                 if delta < cutoff*max(a, b)), "20+")


def recovery(games, t):
    bins = collections.defaultdict(collections.Counter)
    for game in games:
        gold = {row[0]: row[1:] for row in game["gold"]}
        if t not in gold:
            bins["ended-before" if game["tick"] < t else "missing"]["n"] += 1
            continue
        a, b = gold[t]
        bucket = bins[deficit(a, b)]
        bucket["n"] += 1
        if a == b:
            continue
        team = int(a > b)
        if game["tick"] < t+5400:
            won = game["winner"]
            key = "ended-draw" if won is None else "ended-win" if won == team else "ended-loss"
        elif t+5400 not in gold:
            key = "missing-horizon"
        else:
            later = gold[t+5400]
            key = "ahead" if later[team] > later[1-team] else "tied" if later[team] == later[1-team] else "behind"
        bucket[key] += 1
    return bins


def validate(games):
    if [r["id"] for r in games] != list(range(960)):
        raise ValueError("Expected 960 distinct IDs")
    reference = [g["roster"] for g in games[:48:4]]
    if len({tuple(sorted((tuple(r[:5]), tuple(r[5:])))) for r in reference}) != 12:
        raise ValueError("Repeated mirrored lineup pair")
    for i, g in enumerate(games):
        quartet = games[i-i%4]
        roster = quartet["roster"]
        if (len(roster) != 10 or len(set(roster)) != 10 or g["roster"] != (roster[5:]+roster[:5] if i%2 else roster)
                or roster != reference[i//4%12] or g["row"] != i//4%12+1 or g["seed"] != 51000+i//48
                or g["inverse"] != bool(i & 2) or g["swap"] != bool(i & 1)
                or g["winner"] not in (0, 1, None) or not 0 < g["tick"] <= 54000
                or len({p["Id"] for p in g["players"]}) != 10
                or (g["tick"] < 54000 and not g["core"])):
            raise ValueError(f"Bad grouping or final state in row {i}")


def score(winner):
    return .5 if winner is None else 1-winner


def first_towers(games):
    counts = collections.Counter()
    for g in games:
        hits = [b for b in g["destroyed"] if not b["core"] and b["tick"] == g["first"]]
        counts["none" if not hits else "simultaneous" if len(hits)>1 else str(hits[0]["route"])] += 1
    total = sum(counts.values()) - counts["none"]
    single = total - counts["simultaneous"]
    all_hits = {k: counts[k]/total for k in ("0","1","2","simultaneous")} if total else {}
    alone = {k: counts[k]/single for k in ("0","1","2")} if single else {}
    return counts, all_hits, alone


def analyze(games):
    validate(games)
    values = [score(g["winner"]) for g in games]
    groups = [sum(values[k:k+4])/4 for k in range(0, 960, 4)]
    ci = sample(groups)
    towers, by_event, by_lane = first_towers(games)
    mean = sum(values)/960
    return dict(count=960, blue=mean, draws=values.count(.5), ordinary=sum(values[0::4]+values[1::4])/480,
                inverted=sum(values[2::4]+values[3::4])/480, bootstrap95=ci, groups=groups,
                investigate=not (.47 <= mean <= .53 and ci[0] <= .5 <= ci[1]),
                durationTicks=quantiles(g["tick"] for g in games),
                atLimit=sum(g["tick"] == 54000 for g in games),
                belowEight=sum(g["tick"] < 14400 for g in games)/960,
                tower=towers, towerShare=by_event, towerSingleShare=by_lane,
                investigateTower=any(value > .60 for value in by_lane.values()),
                firstTowerTicks=quantiles(g["first"] for g in games if g["first"] >= 0),
                firstObjectiveTicks=quantiles(g["objective"] for g in games if g.get("objective", -1) >= 0),
                recovery={m: recovery(games, m*1800) for m in (5,10,15)})


if __name__ == "__main__":
    assert sum(map(score, [0, 0, None, 1]))/4 == .625
    assert deficit(9000, 10000) == "10-20" and deficit(11400, 12000) == "5-10"
    assert deficit(8000, 10000) == "20+" and deficit(0,0) == "missing"
    assert quantiles(range(1,11))["p50"] == 5
    parser = argparse.ArgumentParser()
    parser.add_argument("matrix")
    with open(parser.parse_args().matrix, encoding="utf-8") as source:
        print(json.dumps(analyze(sorted(map(json.loads, source), key=lambda row: row["id"])), indent=2))
