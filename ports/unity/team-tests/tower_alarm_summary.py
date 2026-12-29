"""Reconcile 20 paired headless tower runs before comparing the two branches."""
from collections import Counter
import json
from pathlib import Path
from statistics import median
import argparse

IDS = [196 * n + seat for n in range(5) for seat in range(4)]
LANES = ("Exp", "Mid", "Gold")


def load(path):
    rows = {}
    with path.open(encoding="utf-8") as file:
        for line in file:
            item = json.loads(line)
            if item["id"] in rows:
                raise ValueError(f"{path}: duplicate {item['id']}")
            rows[item["id"]] = item
    if sorted(rows) != IDS:
        raise ValueError(f"{path}: expected the five preselected quartets")
    return [rows[n] for n in IDS]


def lane(run):
    first = run["losses"]
    return "None" if not first else "Simultaneous" if len(first) > 1 else LANES[first[0]["lane"]]


def summarize(pairs, previous, arena):
    towers = arena["towers"]
    opening_ticks = round(arena["role_opening_sec"] * 30)

    def dispatch_lane(event):
        return LANES[towers[event["tower"]]["route"]]

    def stats(runs):
        losses = [g["losses"][0] for g in runs if len(g["losses"]) == 1]
        gold = [e for e in losses if e["lane"] == 2]
        return dict(first=dict(Counter(map(lane, runs))), single=len(losses),
                    gold_share_single=len(gold) / len(losses) if losses else None,
                    gold_no_wave=sum(not g["wave"] for g in gold),
                    gold_defended=sum(bool(g["defenders"]) for g in gold),
                    median_first_tick=median(g["tick"] for g in runs if g["losses"])
                        if any(g["losses"] for g in runs) else None,
                    uncovered_hits=sum(g["uncoveredHits"] for g in runs if len(g["losses"]) == 1),
                    uncovered_hp=sum(g["uncoveredHP"] for g in runs if len(g["losses"]) == 1),
                    uncovered_shield=sum(g["uncoveredShield"] for g in runs if len(g["losses"]) == 1))

    for row, old in zip(pairs, previous, strict=True):
        i = row["id"]
        control = row["control"]
        first = control["losses"][0] if control["losses"] else {}
        if (row["seed"] != 51000 + i // 48 or row["inverse"] != bool(i & 2) or
                row["swap"] != bool(i & 1) or row["row"] != 1 + i // 4 % 12 or old["id"] != i or
                row["seed"] != old["seed"] or row["inverse"] != old["inverse"] or
                control["tick"] != old["first"] or first.get("lane") != old["lane"] or
                first.get("side") != old["side"] or len(first.get("defenders", [])) != old["defenders"]):
            raise ValueError(f"Control did not match previous measurement for {i}")
        active = row["alarm"]
        if not active["dispatches"] and any(control[key] != active[key] for key in
                ("tick", "losses", "heroHits", "uncoveredHits", "uncoveredHP", "uncoveredShield")):
            raise ValueError(f"Unexplained divergence without any dispatch for {i}")
        if any(e["tick"] >= active["tick"] or e["role"] not in ("Roam", "Jungle")
               for e in active["dispatches"]):
            raise ValueError(f"Bad dispatch for {i}")
        if any(towers[e["tower"]]["team"] != e["team"] or
               (e["role"] == "Jungle" and e["tick"] < opening_ticks)
               for e in active["dispatches"]):
            raise ValueError(f"Dispatch to an opposing tower or early jungle diversion for {i}")

    control = [row["control"] for row in pairs]
    alarm = [row["alarm"] for row in pairs]
    dispatch = [e for g in alarm for e in g["dispatches"]]
    diff = [b["tick"] - a["tick"] for a, b in zip(control, alarm) if a["losses"] and b["losses"]]
    return dict(control_matched=len(previous), control=stats(control), alarm=stats(alarm),
                dispatched_ids=[g["id"] for g in pairs if g["alarm"]["dispatches"]],
                dispatched_shield_only=sum(e["shieldOnly"] for e in dispatch),
                dispatched_by_role=dict(Counter(e["role"] for e in dispatch)),
                dispatched_by_lane=dict(Counter(map(dispatch_lane, dispatch))),
                dispatched_gold_ids=[g["id"] for g in pairs if any(
                    dispatch_lane(e) == "Gold" for e in g["alarm"]["dispatches"])],
                dispatched_ticks=dict(Roam=sum(g["alarmRoamTicks"] for g in alarm),
                                      Jungle=sum(g["alarmJungleTicks"] for g in alarm)),
                paired_median_delta_ticks=median(diff) if diff else None,
                paired_later=sum(d > 0 for d in diff), paired_earlier=sum(d < 0 for d in diff),
                paired_same=sum(d == 0 for d in diff),
                lane_transitions=dict(Counter(f"{lane(a)}->{lane(b)}" for a, b in zip(control, alarm))),
                by_id=[dict(id=g["id"], control_lane=lane(g["control"]), control_tick=g["control"]["tick"],
                            alarm_lane=lane(g["alarm"]), alarm_tick=g["alarm"]["tick"],
                            dispatches=len(g["alarm"]["dispatches"])) for g in pairs])


if __name__ == "__main__":
    cmd = argparse.ArgumentParser(description=__doc__)
    cmd.add_argument("pairs", type=Path)
    cmd.add_argument("previous", type=Path)
    cmd.add_argument("--map", type=Path, default=Path(__file__).resolve().parents[1] /
                     "Art/Map/arena_three_lane.json")
    args = cmd.parse_args()
    arena = json.loads(args.map.read_text(encoding="utf-8-sig"))
    print(json.dumps(summarize(load(args.pairs), load(args.previous), arena), indent=2))
