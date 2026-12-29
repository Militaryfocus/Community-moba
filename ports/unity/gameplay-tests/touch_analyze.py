"""MOB-03: audit an exported local arena-last-10s.txt without trusting its summary."""
import argparse
import csv
import json
import math
import re
from pathlib import Path

HEADER = ("warm,class,match,fps,unityFrame,unityTick,responseFrame,responseTick,"
          "androidToUnityMs,unityToResponseMs,androidToResponseMs")
NAMES = ("movement", "roll", "cancel")


def percentile(samples):
    return sorted(samples)[math.ceil(.95 * len(samples)) - 1] if samples else None


def analyze(text):
    lines = text.splitlines()
    if not lines or not re.match(r"^rules=3 version=\S+ ", lines[0]):
        raise ValueError("Expected local gameplay v3 device mark")
    begin = lines.index(HEADER)
    meta = [re.fullmatch(r"activeTicksToWarm=(\d+) returns=(\d+)", s) for s in lines[:begin]]
    (match,) = [m for m in meta if m]
    ticks, returns = map(int, match.groups())
    if not 0 <= ticks <= 36000:
        raise ValueError("Invalid active time")
    end = next((i for i in range(begin + 1, len(lines)) if lines[i].startswith("ageMs,")), len(lines))
    groups = {(w, k): [] for w in range(2) for k in range(3)}
    for row in csv.reader(lines[begin + 1:end]):
        warm, kind, game, fps, frame, tick, after, applied, age, delay, total = row
        key = int(warm), int(kind)
        if key not in groups or (key[0] and ticks != 36000):
            raise ValueError("Unknown group or incomplete warmup")
        if min(int(frame), int(tick)) < 0 or int(game) <= 0 or int(fps) <= 0:
            raise ValueError("Invalid origin")
        if bool(after) != bool(applied) or bool(delay) != bool(after) or bool(total) != bool(age and delay):
            raise ValueError("Incomplete fields in touch record")
        if after and (int(after) < int(frame) or int(applied) <= int(tick)):
            raise ValueError("Impossible response chronology")
        if age and not 0 <= int(age) <= 500:
            raise ValueError("Invalid Android duration")
        if delay and not 0 <= float(delay) <= 1000:
            raise ValueError("Invalid response duration")
        if total and (not math.isfinite(float(total)) or abs(float(total)-float(delay)-int(age)) > .002):
            raise ValueError("Duration mismatch")
        if len(groups[key]) >= 100:
            raise ValueError("Unexpected attempt beyond cap")
        groups[key].append((int(fps), int(age) if age else None, float(delay) if delay else None,
                            float(total) if total else None))
    result = {}
    for (warm, kind), rows in groups.items():
        modes = sorted({row[0] for row in rows})
        threshold = {60: 100, 30: 150}.get(modes[0]) if len(modes) == 1 else None
        observed = [a for _, a, _, _ in rows if a is not None]
        confirmed = [t for _, _, _, t in rows if t is not None]
        eligible = len(confirmed) == 100 and threshold is not None
        result[("warm" if warm else "initial")+"_"+NAMES[kind]] = {
            "fps": modes, "n": len(rows), "unknown_native": len(rows)-len(observed),
            "unconfirmed": sum(d is None for _, _, d, _ in rows),
            "handling_p95_ms": percentile(observed), "confirmed_p95_ms": percentile(confirmed),
            "limit_ms": threshold, "within_budget": percentile(confirmed) <= threshold if eligible else None,
        }
    # Device identity, visual response and stuck controls require independent observation.
    return {"build": lines[0].split()[1].split("=")[1], "resumptions": returns,
            "ten_resumptions_observed": returns >= 10, "measurements": result}


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("mark", type=Path)
    print(json.dumps(analyze(cli.parse_args().mark.read_text(encoding="utf-8-sig")), indent=2))
