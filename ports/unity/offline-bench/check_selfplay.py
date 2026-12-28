#!/usr/bin/env python3
"""Check paired policy inference after building OfflineBench in Release mode."""
import csv
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


def require(condition, message):
    if not condition:
        raise AssertionError(message)


def check(tmp):
    bench = Path(__file__).resolve().parent
    unity = bench.parent
    data = unity.parents[1] / "data/balance"
    upgrades = tmp / "upgrades.json"
    subprocess.run([sys.executable, unity / "adapt_upgrades.py", data / "upgrades.json", upgrades],
                   check=True)
    cmd = [os.environ.get("DOTNET", "dotnet"), bench / "bin/Release/net8.0/OfflineBench.dll",
           data, "2", upgrades, "100"]
    clean = {k: v for k, v in os.environ.items() if not k.startswith("RUBEZH_")}
    defaults = dict(MAP_LAYOUT=unity / "Art/Map/arena_three_lane.json",
                    PAIRED_ROSTERS="1", BOT_PILOT="opening")

    matches = 0

    def run(a=None, b=None, reject=None, audit=False, **options):
        nonlocal matches
        if audit:
            options["COMBAT_AUDIT"] = "1"
        config = dict(defaults, POLICY_A=a, POLICY_B=b)
        config.update(options)
        env = {**clean, **{"RUBEZH_" + k: str(v) for k, v in config.items() if v is not None}}
        proc = subprocess.run(cmd, cwd=tmp, env=env, capture_output=True, text=True, timeout=180)
        rows = list(csv.DictReader(proc.stdout.splitlines()))
        if reject:
            require(proc.returncode != 0 and not rows and proc.stderr.strip(),
                    f"Expected rejection before match start for {reject}")
            return
        require(proc.returncode == 0, proc.stderr)
        require([(r["seed"], r["pair_leg"]) for r in rows] == [("100", "0"), ("100", "1")],
                "Expected both legs at seed 100")
        for side, other in (("blue_roster", "red_roster"), ("red_roster", "blue_roster")):
            roster = rows[0][side].split("|")
            require(len(roster) == len(set(roster)) == 5 and all(roster)
                    and rows[0][side] == rows[1][other], f"Invalid or unswapped {side}")
        if config.get("REPLAY_AUDIT") == "1":
            markers = re.findall(r"^REPLAY_AUDIT_OK seed=100 leg=(\d+) frames=[1-9]\d* .* SHA=\S+$",
                                 proc.stderr, re.MULTILINE)
            require(markers == ["0", "1"], "Missing replay roundtrip for one or both legs")
        if audit:
            records = re.findall(r"^COMBAT_AUDIT seed=100 leg=([01]) team=([01]) combo=(\d+) dodge=(\d+) ambush=(\d+) teamplay=(\d+)$",
                                 proc.stderr, re.MULTILINE)
            require([(x[0], x[1]) for x in records] == [("0", "0"), ("0", "1"), ("1", "0"), ("1", "1")],
                    "Missing per-team combat counters")
            for leg, side, *counts in records:
                require((sum(map(int, counts)) > 0) == (side == leg),
                        "A combat policy failed to follow its roster or changed the opponent")
        matches += len(rows)
        return rows

    def policy(name, weights, **extra):
        path = tmp / (name + ".json")
        obj = {"schema": 1, "weights": weights, **extra}
        path.write_text(json.dumps(obj), encoding="utf-8")
        return path

    zeros = [0.0] * 32
    zero = policy("neutral", zeros)
    active = policy("active", [3.0, -3.0, -1.5, 2.0] * 8)
    baseline = run()
    require(run(zero, zero) == baseline, "Zero weights changed baseline results")
    trial = run(active, "baseline", REPLAY_AUDIT="1")
    require(trial == run(active, "baseline"), "Policy results are not reproducible")
    require(all(x != y for x, y in zip(trial, baseline)), "Policy had no effect in a leg")

    bundled = json.loads((data / "bot.json").read_text())["self_play"]
    installed = tmp / "bundled.json"
    installed.write_text(json.dumps(bundled))
    picker = dict(PICKER_DRAFT="1")
    require(run(**picker) == run("baseline", "baseline", **picker),
            "External policies changed the preferred hero on the default picker sweep")
    picker["PICKER_SEEDED"] = "1"
    full = run(BOT_MIX="5", REPLAY_AUDIT="1", **picker)
    require(full == run(installed, installed, **picker), "Bundled tactics diverge from direct policy inference")
    require(full != run(**picker), "Bundled bot model is inactive")
    run(PICKER_SEEDED="1", reject="missing picker draft")
    # Schema 2 with a zero combat tail is bit-for-bit schema 1 on this sweep.
    neutral = policy("neutral2", bundled["weights"] + zeros, schema=2)
    require(run(neutral, neutral, **picker) == full, "Neutral combat outputs changed the tactical baseline")
    force = policy("forced", bundled["weights"] + [3.0, *([0.0] * 7)] * 4, schema=2)
    run(force, installed, REPLAY_AUDIT="1", audit=True, **picker)
    combat = json.loads((data / "bot.json").read_text())["self_play_combat"]
    require(combat["schema"] == 2 and combat["weights"][:32] == bundled["weights"],
            "Bundled combat profile lost the tactical reference")
    candidate = policy("combat", combat["weights"], schema=2)
    trained = run(BOT_MIX="6", REPLAY_AUDIT="1", **picker)
    require(trained == run(candidate, candidate, **picker), "Bundled and external combat policies diverge")
    require(trained != full, "The combat profile did not change either match")
    run(candidate, installed, SCREEN="A", reject="missing combat opponent", **picker)
    run(candidate, candidate, SCREEN="C", reject="unknown screen side", **picker)
    run(candidate, candidate, SCREEN="B", reject="unseeded screen")
    run(candidate, candidate, EXPERIMENT_BAN="1", reject="ban outside picker")
    run(candidate, candidate, SCREEN="B", EXPERIMENT_BAN="1", REPLAY_AUDIT="1", **picker)
    trial2000 = json.loads((data / "bot.json").read_text())["self_play_trial_2000"]
    for frozen, expected in (
        (combat, "35314c4dd1cfbb65c9674d8889a4204fe0a76370ebf5cf564accbcf0808f8a0a"),
        (trial2000, "3365a7809d37fd59c28474817532c4c4baa58b7f66307f1fa95f64f398a6a7ad"),
    ):
        raw = json.dumps(frozen, sort_keys=True, separators=(",", ":"), allow_nan=False) + "\n"
        require(hashlib.sha256(raw.encode()).hexdigest() == expected, "Series 715023 model mismatch")
    trial_file = policy("trial2000", trial2000["weights"], schema=2)
    experimental = run(BOT_MIX="7", REPLAY_AUDIT="1", **picker)
    require(experimental == run(trial_file, trial_file, **picker), "Wrong trial policy in game or replay")
    require(experimental != trained, "Trial had no measurable effect on either leg")
    squad = run(BOT_MIX="8", REPLAY_AUDIT="1", **picker)
    require(squad == run(BOT_MIX="8", **picker), "Squad replay changed the result")
    require(squad != trained, "Squad policy inactive in both matches")
    run(BOT_MIX="9", reject="unknown mix")
    run(candidate, candidate, SQUAD="C", reject="unknown squad team", **picker)
    run(candidate, candidate, SQUAD="A", SCREEN="B", reject="mixed experiments", **picker)
    run(force, installed, SELFPLAY_SEEDS="100,101", reject="wrong planned batch size", **picker)
    run(force, installed, SELFPLAY_SEEDS="101", reject="wrong initial planned seed", **picker)
    run(force, installed, SELFPLAY_SEEDS="100", reject="planned seeds outside picker")
    run(active, "baseline", BOT_MIX="1", reject="ambiguous policy sources")
    run(active, reject="missing B")
    run(b=active, reject="missing A")
    run(active, tmp / "missing.json", reject="missing file")
    broken = tmp / "broken.json"
    broken.write_text("{", encoding="utf-8")
    run("baseline", broken, reject="malformed JSON")
    for bad in (policy("short", zeros[:-1]), policy("long", zeros + [1]),
                policy("schema", zeros, schema=2), policy("mismatch", zeros * 2),
                policy("schema3", zeros * 2, schema=3), policy("bad_tail", zeros + zeros[:-1] + [4], schema=2), policy("extra", zeros, extra=True),
                policy("high", [3.01] + zeros[1:]), policy("low", [-3.01] + zeros[1:]),
                policy("nonfinite", [1e100] + zeros[1:]), policy("text", ["0"] + zeros[1:])):
        run(bad, "baseline", reject=bad.name)
    for option in (dict(PAIRED_ROSTERS="0"), dict(BOT_PILOT="original"), dict(MAP_LAYOUT=None),
                   dict(BASELINE_BOTS="1"), dict(AUTHORITY_QA="1")):
        run(active, "baseline", reject=option, **option)
    print(f"PASS self-play policies: {matches} matches, both schemas, team isolation, zero parity, repeatability, replay and validation")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as directory:
        check(Path(directory).resolve())
