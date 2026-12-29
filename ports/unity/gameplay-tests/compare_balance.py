"""BAL-01..06. Compare complete, ID-aligned matrices, using actual contact ownership for tower HP."""
from collections import Counter
import argparse
import json
from pathlib import Path
from statistics import mean

from analyze import analyze, quantiles


def read(path):
    with path.open(encoding="utf-8-sig") as src:
        return sorted(map(json.loads, src), key=lambda game: game["id"])


def pressure(games):
    hits = Counter()
    hp = Counter()
    shields = Counter()
    defenders = Counter()
    jungle = Counter()
    roam = Counter()
    wave_sizes = Counter()
    for game in games:
        heroes = {hero["Id"]: hero for hero in game["positions"]}
        if len(heroes) != 10 or len({(p["Team"], p["role"]) for p in heroes.values()}) != 10:
            raise ValueError(f"Bad position assignment in match {game['id']}")
        losses = [t for t in game["destroyed"] if not t["core"] and t["tick"] == game["first"]]
        if len(losses) != 1:
            continue
        tower = losses[0]
        lane = tower["route"]
        hits[lane] += 1
        wave_sizes[lane, len(tower["wave"])] += 1
        present = [heroes[h] for h in tower["nearby"] if heroes[h]["Team"] == tower["defender"]]
        defenders[lane] += bool(present)
        for attack in game["contributors"]:
            if attack["tower"] != tower["idx"]:
                continue
            if attack["lastHit"] > tower["tick"] or attack["firstHit"] > attack["lastHit"]:
                raise ValueError("Invalid contact interval")
            source = attack["hero"]
            role = "wave" if source == -1 else heroes[source]["role"]
            if source != -1 and heroes[source]["Team"] == tower["defender"]:
                raise ValueError("Defender in tower contact list")
            hp[lane, role] += attack["hp"]
            shields[lane, role] += attack["shield"]
        for role, counts in [("Jungle", jungle), ("Roam", roam)]:
            counts[lane] += any(a["tower"] == tower["idx"] and a["hero"] in heroes and
                                heroes[a["hero"]]["role"] == role for a in game["contributors"])

    def shares(table, lane):
        total = sum(v for (k, _), v in table.items() if k == lane)
        return {source: round(v/total, 6) for (k, source), v in sorted(table.items()) if k == lane and v} if total else {}

    return {str(k): dict(single=n, undefended_10m=n-defenders[k], hp_share=shares(hp, k),
                         shield_share=shares(shields, k), touched_jungle=jungle[k], touched_roam=roam[k],
                         wave_histogram={str(size): v for (lane, size), v in sorted(wave_sizes.items()) if k == lane})
            for k, n in sorted(hits.items())}


def after_breach(game):
    breach = min((b["tick"] for b in game["destroyed"] if not b["core"] and b["tier"] == 2), default=None)
    return game["tick"] - breach if breach is not None else None


def compare(before, after):
    a, b = analyze(before), analyze(after)
    if any(x["roster"] != y["roster"] for x, y in zip(before, after)):
        raise ValueError("Rosters differ within matched pair")
    shifts = {k: b["towerSingleShare"][k] - v for k, v in a["towerSingleShare"].items() if k in b["towerSingleShare"]}
    delta = [y["tick"] - x["tick"] for x, y in zip(before, after)]
    def breach(games):
        values = [d for game in games if (d := after_breach(game)) is not None]
        return dict(n=len(values), ticks=quantiles(values))
    return dict(shift=shifts, investigate=b["investigateTower"] or any(abs(v) >= .08-1e-12 for v in shifts.values()),
                pressure=pressure(after), duration_delta_ticks=quantiles(delta), faster=sum(v < 0 for v in delta),
                mean_delta_seconds=mean(delta)/30, from_first_t3=[breach(before), breach(after)])


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("before", type=Path)
    cli.add_argument("after", type=Path)
    opt = cli.parse_args()
    print(json.dumps(compare(read(opt.before), read(opt.after)), indent=2))
