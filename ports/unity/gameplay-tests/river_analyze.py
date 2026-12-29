"""Validate the paired river experiment. Never infer player decisions from bots."""
import argparse
import json
from pathlib import Path
from statistics import mean, median


def summarize(path, pairs=240):
    rows = {}
    for line in path.read_text().splitlines():
        item = json.loads(line)
        number = item["id"]
        if number in rows or not 0 <= number < 4 * pairs:
            raise ValueError(f"Unexpected or duplicate match {number}")
        if (item["enabled"], item["swap"], item["row"], item["seed"]) != (
            bool(number & 2), bool(number & 1), number // 4 % 12 + 1, 51000 + number // 48
        ):
            raise ValueError(f"Profile mismatch in match {number}")
        rows[number] = item
    missing = set(range(4 * pairs)) - rows.keys()
    if missing:
        raise ValueError(f"Missing {len(missing)} runs. No inference on an incomplete matrix.")
    off = [rows[n] for n in sorted(rows) if not n & 2]
    on = [rows[item["id"] + 2] for item in off]

    def total(field):
        return sum(item[field] for item in on)

    def difference(field, per_second=False):
        delta = [(b[field] - a[field]) / (30 if per_second else 1)
                 for a, b in zip(off, on) if a[field] >= 0 and b[field] >= 0]
        return dict(n=len(delta), mean=mean(delta) if delta else None,
                    median=median(delta) if delta else None)

    attempts = total("attempted")
    successes = total("captures")
    replayed = sum(x["replay"] for x in rows.values())
    if replayed < 4 or any(x["attempted"] for x in off):
        raise ValueError("Invalid control or missing replay checks")
    if attempts != total("interruptions") + successes + total("disabled"):
        # A match can end with an open channel. Report the unresolved attempts.
        pending = attempts - total("interruptions") - successes - total("disabled")
        if pending < 0:
            raise ValueError("Impossible channel counts")
    else:
        pending = 0
    return dict(
        matches=len(rows), mirrored_pairs_per_profile=pairs, replayed=replayed,
        first_tower_delta_seconds=difference("first", True),
        tower_hp_loss_delta=difference("towerLoss"), tower_hp_lost_while_away=total("whileAwayDamage"),
        roaming_seconds=total("awayTicks") / 30, journeys=total("plans"), bot_attempts=total("botAttempts"),
        attempts=attempts, captures=successes, interruptions=total("interruptions"), pending=pending,
        interruption_rate=total("interruptions") / attempts if attempts else None,
        successful_removals=total("disabled"), first_contacts=total("firstContacts"),
        matches_with_capture=sum(x["captures"] > 0 for x in on),
        pairs_with_capture=sum(a["captures"] + b["captures"] > 0 for a,b in zip(on[::2],on[1::2])),
        bot_trial_valid=pairs == 240 and total("botAttempts") > 0,
        human_sessions=None, deliberate_skips=None, enable=False,
    )


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("input", type=Path)
    cli.add_argument("--pairs", type=int, default=240, choices=range(1,241), metavar="N")
    params = cli.parse_args()
    print(json.dumps(summarize(params.input, params.pairs), indent=2))
