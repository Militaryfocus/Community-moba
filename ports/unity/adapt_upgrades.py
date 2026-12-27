#!/usr/bin/env python3
"""Convert dictionary-shaped skill upgrades to Unity JsonUtility DTOs, with no balance edits."""
import argparse
import json
from pathlib import Path


def adapt_upgrades(data):
    data = dict(data)
    if not 0 <= data.get("rank_step", 0) <= .04:
        raise ValueError("Skill rank step must be between 0 and 0.04")
    for field, fallback in (("power_by_slot", "potency_multiplier"),
                            ("cooldown_by_slot", "cooldown_multiplier")):
        values = data.get(field, {})
        if any(key not in {"0", "1", "2"} for key in values):
            raise ValueError(f"{field} references an unknown skill slot")
        data[field] = [values.get(str(slot), data[fallback]) for slot in range(3)]

    data["power_by_skill"] = [{"key": key, "value": value}
                              for key, value in sorted(data.get("power_by_skill", {}).items())]
    slots = set()
    last_level = 0
    for tier in data.get("tiers", []):
        level, slot = tier["level"], tier["skill_slot"]
        if level <= last_level or slot not in range(3) or slot in slots:
            raise ValueError("Skill upgrade tiers must ascend and use unique slots")
        slots.add(slot)
        last_level = level
    return (json.dumps(data, ensure_ascii=False, indent=2) + "\n").encode()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.write_bytes(adapt_upgrades(json.loads(args.source.read_text(encoding="utf-8"))))
