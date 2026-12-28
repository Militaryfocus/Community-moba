"""Measure checkpoint scaling only. No simulated outcomes may leave the temporary database."""
from pathlib import Path
import random
import tempfile
import time
from unittest.mock import patch

import tactics3 as t
from test_audit_tactics3 import PLAN, CFG, synthetic


def main():
    rng = random.Random(118)
    def noisy(*args):
        pairs = synthetic(*args)
        for pair in pairs:
            for rows in pair:
                for row in rows:
                    row.update(winner=rng.randrange(2), timeout=int(rng.randrange(25) == 0))
        return pairs

    start = time.monotonic()
    with tempfile.TemporaryDirectory() as tmp, patch.object(t, "crossed", noisy):
        state = Path(tmp) / "league"
        with t.locked(state, False) as db:
            t.initialize(db, CFG, PLAN)
        for offset in range(0, 10000, 100):
            with t.locked(state, True) as db:
                n, center = t.resume_at(db, CFG, PLAN)
                t.require(offset == n, "Lost progress")
                for g in range(n, n+100):
                    center = t.generation(db, None, None, PLAN, 10, g, center)
        with t.locked(state, True) as db:
            t.require(t.resume_at(db, CFG, PLAN) == (10000, center), "Resume failed")
            t.require(t.audit(db, PLAN, 10, 10000) == center, "Selection audit failed")
            total = 0
            for g in range(10000):
                rec = t.record(db, g)
                scores = [[sum(rows), -rows.count(0)] for rows in rec["outcomes"]]
                t.require(scores == rec["scores"] and scores.index(max(scores)) == rec["selected"],
                          "Incorrect scores")
                total += sum(map(len, rec["outcomes"]))
            t.require(total == 1000000, "Incorrect count")
            t.require(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)], "Corruption")
        print("SYNTHETIC ONLY", total, "outcomes, 100 restarts, bytes",
              (state / "league.sqlite3").stat().st_size, "seconds", round(time.monotonic()-start, 2))


if __name__ == "__main__":
    main()
