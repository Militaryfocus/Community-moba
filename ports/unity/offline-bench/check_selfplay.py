#!/usr/bin/env python3
"""Check paired policy inference after building OfflineBench in Release mode."""
import csv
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

    def run(a=None, b=None, reject=None, **options):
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
    run(BOT_MIX="6", reject="unknown mix")
    run(active, "baseline", BOT_MIX="1", reject="ambiguous policy sources")
    run(active, reject="missing B")
    run(b=active, reject="missing A")
    run(active, tmp / "missing.json", reject="missing file")
    broken = tmp / "broken.json"
    broken.write_text("{", encoding="utf-8")
    run("baseline", broken, reject="malformed JSON")
    for bad in (policy("short", zeros[:-1]), policy("long", zeros + [1]),
                policy("schema", zeros, schema=2), policy("extra", zeros, extra=True),
                policy("high", [3.01] + zeros[1:]), policy("low", [-3.01] + zeros[1:]),
                policy("nonfinite", [1e100] + zeros[1:]), policy("text", ["0"] + zeros[1:])):
        run(bad, "baseline", reject=bad.name)
    for option in (dict(PAIRED_ROSTERS="0"), dict(BOT_PILOT="original"), dict(MAP_LAYOUT=None),
                   dict(BASELINE_BOTS="1"), dict(AUTHORITY_QA="1")):
        run(active, "baseline", reject=option, **option)
    print("PASS self-play policies: 18 matches, bundled weights, paired rosters, zero parity, repeatability, replay and validation")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as directory:
        check(Path(directory).resolve())
