"""Cross-check paired OfflineBench CSV, side, siege and role logs. No third-party deps."""
import argparse
import csv
import json
import math
import os
import statistics
import subprocess
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from itertools import product
from pathlib import Path

from audit_paired import side_events, summarize

ROOT = Path(__file__).resolve().parents[3]
UNITY = ROOT / "ports/unity"
STARTS = (100, 5100, 9100, 13100, 20000, 24000, 32100, 40117)
ROLES = ("Exp", "Gold", "Mid", "Jungle", "Roam")
LANES = ("Exp", "Mid", "Gold")
TOWER = json.loads((ROOT / "data/balance/tower.json").read_text())
SIEGE_FIELDS = ("hero_hp", "creep_hp", "hero_shield", "creep_shield", "shield_gold",
                "pressure_ticks", "undefended_ticks", "roam_ticks")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def parse(lines, rows, picker, inverted):
    """Match one and only one complete series. Never pool recurring seeds across modes."""
    summarize(rows)
    side_events(rows, [lines])
    keys = {(int(r["seed"]), int(r["pair_leg"])): r for r in rows}
    sides, roles, towers = {}, defaultdict(dict), defaultdict(dict)
    for line in lines:
        if not line.startswith(("SIEGE_AUDIT ", "ROLE_AUDIT ", "SIDE_AUDIT ")):
            continue
        tag, *items = line.split()
        e = dict(item.split("=", 1) for item in items)
        key = int(e["seed"]), int(e["leg"])
        require(len(e) == len(items) and key in keys, f"Bad {tag} key {key}")
        if tag == "SIDE_AUDIT":
            sides[key] = e
            continue
        duration = round(float(keys[key]["duration_s"]) * 30)
        require(duration >= 0, f"Bad duration {key}")
        team = int(e["team"])
        require(team in (0, 1), f"Invalid team {key}")
        if tag == "ROLE_AUDIT":
            role = e["role"]
            require((int(e["picker"]), int(e["inverted"])) == (picker, inverted), f"Mixed run {key}")
            require(role in ROLES and (team, role) not in roles[key], f"Bad/duplicate role {key}")
            gold = int(e["gold106"])
            cast = int(e["farm_skill_tick"])
            require(gold >= 0 and duration >= 106*30 and
                    0 <= int(e["navigation_stall_ticks"]) <= duration, f"Missing role stats {key}")
            require(0 <= cast <= duration and (not cast or cast % 6 == (ROLES.index(role) + key[0]) % 6),
                    f"Farm skill scheduled by wrong role {key} {role}")
            roles[key][team, role] = (gold, int(e["navigation_stall_ticks"]))
            continue
        route = int(e["route"])
        require(route in range(3) and (team, route) not in towers[key], f"Bad/duplicate tower {key}")
        tick, actor = int(e["first_tick"]), int(e["actor"])
        require((tick == actor == 0 and e["source"] == "none") or
                (tick > 0 and actor > 0 and e["source"] in ("hero", "creep", "lord")), f"Bad kill {key}")
        hp, creep, shield, wave, credit = (float(e[k]) for k in
            ("hero_hp", "creep_hp", "hero_shield", "creep_shield", "shield_gold"))
        require(all(math.isfinite(x) and x >= 0 for x in (hp, creep, shield, wave, credit)),
                f"Bad damage {key}")
        require(hp + creep <= TOWER["hp_max"] + .1 and
                (not tick or abs(hp + creep - TOWER["hp_max"]) <= .1) and
                shield + wave <= TOWER["outer_shield_hp"] + .1 and
                abs(credit - shield * TOWER["shield_gold_per_damage"]) <= .1, f"Bad settlement {key}")
        limit = round(float(keys[key]["first_tower_s"]) * 30)
        if limit < 0:
            limit = duration
        require(limit <= duration, f"Impossible first tick {key}")
        require(0 <= int(e["undefended_ticks"]) <= int(e["pressure_ticks"]) <= limit and
                0 <= int(e["roam_ticks"]) <= int(e["pressure_ticks"]) and
                all(0 <= int(e[k]) <= limit for k in ("jungle_tick", "wave_tick")), f"Bad presence {key}")
        towers[key][team, route] = e

    matches = []
    for key, row in keys.items():
        require(len(towers[key]) == 6 and len(roles[key]) == 10, f"Incomplete telemetry {key}")
        hits = [(team, lane, int(e["first_tick"])) for (team, lane), e in towers[key].items()
                if int(e["first_tick"])]
        teams = {team for team, _, _ in hits}
        first = 2 if len(teams) > 1 else next(iter(teams), -1)
        require(first == int(sides[key]["first"]) and len(hits) <= int(row["towers"]), f"First side {key}")
        expected = round(float(row["first_tower_s"]) * 30)
        require(({t for _, _, t in hits} == {expected}) if hits else expected < 0, f"First tick {key}")
        # A multi-tower tick counts once, never let array order pick its lane.
        lane = LANES[hits[0][1]] if len(hits) == 1 else "multiple" if hits else "absent"
        matches.append(dict(seed=key[0], leg=key[1], picker=picker, inverted=inverted,
                            rosters=(row["blue_roster"], row["red_roster"]),
                            win=-1 if int(row["timeout"]) else int(row["winner"]),
                            first=first, lane=lane, spirit=int(sides[key]["spirit"]),
                            jungle=roles[key][1, "Jungle"][0] - roles[key][0, "Jungle"][0],
                            roles=roles[key], towers=towers[key]))
    return matches


def report(games):
    def counts(name, rows):
        c = Counter(r[name] for r in rows)
        return dict(blue=c[0], red=c[1], simultaneous=c[2], absent=c[-1])

    wins = counts("win", games)
    core = wins["blue"] + wins["red"]
    # One observation per seed for uncertainty, including both legs and any
    # repeated conditions. These are descriptive estimates, not player odds.
    by_seed = defaultdict(list)
    for game in games:
        by_seed[game["seed"]].append(game["jungle"])
    samples = [statistics.mean(v) for v in by_seed.values()]
    delta = statistics.mean(samples)
    half = 1.96 * statistics.stdev(samples) / math.sqrt(len(samples)) if len(samples) > 1 else None
    return dict(matches=len(games), wins=wins, first_tower=counts("first", games),
                first_spirit=counts("spirit", games),
                lanes={lane: counts("first", [r for r in games if r["lane"] == lane])
                       for lane in (*LANES, "multiple", "absent")},
                jungle_gold106_red_minus_blue=round(delta, 2),
                jungle_ci95=None if half is None else [round(delta-half, 2), round(delta+half, 2)],
                core_ok=100 * core >= 95 * len(games),
                win_band_ok=core > 0 and 45 * core <= 100 * wins["blue"] <= 55 * core)


def diagnostics(games):
    # Include the unbroken towers too. Conditioning on the winning lane
    # would inflate damage and could mask an early rotation difference.
    result = {}
    for team, color in enumerate(("blue", "red")):
        lanes = {}
        for route, name in enumerate(LANES):
            events = [g["towers"][team, route] for g in games]
            avg = {k: round(statistics.fmean(float(e[k]) for e in events), 3) for k in SIEGE_FIELDS}
            sources = Counter(e["source"] for e in events if int(e["first_tick"]))
            lanes[name] = dict(mean=avg, destroyed_on_first_tick_by=dict(sources),
                               waves_in_range=sum(int(e["wave_tick"]) > 0 for e in events),
                               jungler_in_range=sum(int(e["jungle_tick"]) > 0 for e in events))
        roles = {}
        for role in ROLES:
            gold, stalls = zip(*(g["roles"][team, role] for g in games))
            roles[role] = dict(mean_gold106=round(statistics.fmean(gold), 2),
                               mean_stall_ticks=round(statistics.fmean(stalls), 2))
        result[color] = dict(lanes=lanes, roles=roles)
    return result


def read_series(stem, picker, inverted, start, count):
    with stem.with_suffix(".csv").open(newline="") as stream:
        rows = list(csv.DictReader(stream))
    actual = [(int(r["seed"]), int(r["pair_leg"])) for r in rows]
    require(actual == [(start + 37*(i//2), i % 2) for i in range(count)], f"Series mismatch {stem}")
    return parse(stem.with_suffix(".log").read_text().splitlines(), rows, picker, inverted)


def run_series(stem, picker, inverted, start, count, upgrades):
    env = {k: v for k, v in os.environ.items() if not k.startswith("RUBEZH_")}
    env.update(RUBEZH_PAIRED_ROSTERS="1", RUBEZH_BOT_PILOT="opening", RUBEZH_SIDE_AUDIT="1",
               RUBEZH_SIEGE_AUDIT="1", RUBEZH_PICKER_DRAFT=str(picker),
               RUBEZH_INVERT_INITIATIVE=str(inverted),
               RUBEZH_MAP_LAYOUT=str(UNITY / "Art/Map/arena_three_lane.json"))
    with stem.with_suffix(".csv").open("x") as out, stem.with_suffix(".log").open("x") as err:
        subprocess.run([env.get("DOTNET", "dotnet"), UNITY / "offline-bench/bin/Release/net8.0/OfflineBench.dll",
                        ROOT / "data/balance", str(count), upgrades, str(start)],
                       check=True, env=env, stdout=out, stderr=err)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=["smoke", "regression", "acceptance", "extended"])
    parser.add_argument("directory", type=Path)
    parser.add_argument("--jobs", type=int, default=2)
    parser.add_argument("--read", action="store_true", help="Only verify existing logs")
    args = parser.parse_args()
    require(1 <= args.jobs <= 32, "Expected 1..32 workers")
    directory = args.directory.resolve()
    count = {"smoke": 12, "regression": 18}.get(args.mode, 108)
    starts = {"smoke": (100,), "regression": STARTS[:6]}.get(args.mode, STARTS)
    orders = (0, 1) if args.mode == "extended" else (0,)
    blocks = list(product(orders, (0, 1), starts))
    upgrades = directory / "upgrades.json"
    if not args.read:
        directory.mkdir(parents=True, exist_ok=False)
        subprocess.run(["python3", UNITY / "adapt_upgrades.py", ROOT / "data/balance/upgrades.json", upgrades], check=True)
        subprocess.run([os.environ.get("DOTNET", "dotnet"), "build", UNITY / "offline-bench/OfflineBench.csproj",
                        "-c", "Release"], check=True)

    def series(block):
        order, picker, start = block
        stem = directory / f"{order}-{picker}-{start}"
        if not args.read:
            run_series(stem, picker, order, start, count, upgrades)
        return read_series(stem, picker, order, start, count)

    with ThreadPoolExecutor(args.jobs) as pool:
        groups = list(pool.map(series, blocks))
    games = [g for group in groups for g in group]
    settings, details, protocol = {}, {}, {}
    seen = {}
    for g in games:
        key = (g["picker"], g["seed"], g["leg"])
        require(g["rosters"] == seen.setdefault(key, g["rosters"]), f"Rosters changed across orders {key}")
    for order, picker in product(orders, (0, 1)):
        name = f"{order}-{picker}"
        subset = [g for g in games if (g["inverted"], g["picker"]) == (order, picker)]
        settings[name] = report(subset)
        details[name] = diagnostics(subset)
        if count == 108:
            protocol[name] = report(subset[:6*count])
    total = report(games)
    result = dict(total=total, by_order_picker=settings, arena13_first_six=protocol, diagnostics=details,
                  series={"-".join(map(str, block)): report(group) for block, group in zip(blocks, groups)})
    if len(orders) == 2:
        half = len(games)//2
        result["initiative_changes"] = {
            k: sum(a[k] != b[k] for a, b in zip(games[:half], games[half:]))
            for k in ("win", "first", "spirit")}
        print("Changed side with reversed initiative", result["initiative_changes"])
    print(json.dumps(total, indent=2))
    for key, entry in settings.items():
        print(key, "wins", entry["wins"], "first", entry["first_tower"],
              "Jungle gold106 R-B", entry["jungle_gold106_red_minus_blue"])
    for key, entry in protocol.items():
        print("ARENA-13 six starts", key, entry["wins"], "in band", entry["win_band_ok"])
    for key, entry in result["series"].items():
        if not entry["win_band_ok"] or not entry["core_ok"]:
            print("Series outside band", key, entry["wins"])
    if not args.read:
        (directory / "summary.json").write_text(json.dumps(result, indent=2) + "\n")

    if args.mode == "smoke":
        for name, metrics in settings.items():
            require(metrics["wins"]["absent"] <= 1, f"Excessive smoke timeouts: {name}")
    if args.mode == "regression":
        for name, metrics in settings.items():
            require(metrics["core_ok"], f"Core finish below 95%: {name}")
    if args.mode in ("acceptance", "extended"):
        # Retain the original MAP-001 acceptance check alongside the matrix.
        original = result["series"]["0-0-100"]
        require(original["core_ok"] and original["win_band_ok"], "Original MAP-001 seed 100 failed")
        for name, metrics in settings.items():
            require(metrics["core_ok"] and metrics["win_band_ok"], f"Core finish or side balance failed: {name}")


if __name__ == "__main__":
    main()
