"""Offline storage/selection tests. Synthetic rows never count as simulator games."""
import csv
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import tactics3 as t

CFG = dict(matches=1_000_000)
PLAN = {name: [[i, [str(i), str(i+1)]] for i in range(base, base+40)]
        for base, name in [(0, "regular"), (40, "banned"), (80, "control")]}


def synthetic(out, pool, batch, banned, candidates, foe):
    def games(win):
        return [dict(seed=s, pair_leg=leg, winner=leg ^ int(not win), timeout=0,
                     blue_roster=teams[leg], red_roster=teams[1-leg])
                for s, teams in batch for leg in range(2)]
    return [(games(True), games(i != 1)) for i in range(len(candidates))]


class League(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name) / "state"
        with t.locked(self.root, False) as db:
            t.initialize(db, CFG, PLAN)

    def test_limit_and_schedule(self):
        for target in [0, 10, 1_000_100]:
            with self.assertRaises(ValueError):
                t.config(0, target, b"[]")
        self.assertEqual(10000 * t.BATCH, t.MAX_MATCHES)
        first = [t.schedule(PLAN, 12, g) for g in range(32)]
        self.assertEqual(first, [t.schedule(PLAN, 12, g) for g in range(32)])
        self.assertEqual(sum(ban for ban, _ in first), 24)
        for flag in (False, True):
            seen = [i for ban, batch in first if ban == flag for i, _ in batch][:40]
            self.assertEqual(len(set(seen)), 40)

    def test_reserved_and_previous(self):
        def preview(out, seed, ban=False):
            if not ban:
                return list(enumerate(t.sp.matchup(r) for r in csv.DictReader(t.HISTORY.read_text().splitlines())
                                      if r["source"] == "combat-training"))
            return [(seed+i, (str(i), "z")) for i in range(201)]
        with patch.object(t.sp, "preview", preview):
            plan = t.drafts(None, 12, {("40", "z")})
        a, b = [{int(k[0]) for _, k in plan[x]} for x in ("banned", "control")]
        self.assertFalse(a & b)
        self.assertTrue((a | b) <= set(range(41, 201)))
        self.assertEqual((len(a), len(b)), (40, 40))
        with patch.object(t.sp, "preview", preview):
            next_plan = t.drafts(None, 42, {tuple(k) for _, k in plan["control"]},
                                 {tuple(k) for _, k in plan["banned"]})
        self.assertTrue(all(int(k[0]) not in a | b for _, k in next_plan["control"]))

    def test_ledger(self):
        names = ["a|b|c|d|e", "b|c|d|e|f", "c|d|e|f|g"]
        plan = dict(regular=[[1, names[:2]]], banned=[], control=[[2, names[1:]]])
        raw = json.loads(t.encode(t.ledger(plan, set(), set())))
        self.assertEqual(t.history_sets(raw), ({tuple(names[:2])}, {tuple(names[1:])}))
        raw["controls"] = raw["training"]
        with self.assertRaises(ValueError):
            t.history_sets(raw)

    @patch.object(t, "crossed", synthetic)
    def test_reject_wrong_selection_even_with_valid_checksum(self):
        with t.locked(self.root, True) as db:
            t.generation(db, None, None, PLAN, 1, 0, t.ZERO)
            entry = t.record(db, 0)
            entry["selected"] = 0
            db.execute("DELETE FROM rounds")
            t.append(db, 0, entry)
            with self.assertRaisesRegex(ValueError, "selection"):
                t.audit(db, PLAN, 1, 1)

    def test_lock_and_configuration(self):
        with t.locked(self.root, True) as db:
            with self.assertRaises(BlockingIOError), t.locked(self.root, True):
                self.fail("parallel writer")
            for cfg, plan in [({}, PLAN), (CFG, {})]:
                with self.assertRaises(ValueError):
                    t.resume_at(db, cfg, plan)

    @patch.object(t, "crossed", synthetic)
    def test_checkpoint_and_damage(self):
        with t.locked(self.root, True) as db:
            center = t.generation(db, None, None, PLAN, 1, 0, t.ZERO)
            self.assertEqual(t.record(db, 0)["selected"], 1)
            self.assertEqual(len(center), 20)
            with patch.object(t, "crossed", side_effect=TimeoutError), self.assertRaises(TimeoutError):
                t.generation(db, None, None, PLAN, 1, 1, center)
        with t.locked(self.root, True) as db:
            self.assertEqual(t.resume_at(db, CFG, PLAN), (1, center))
            db.execute("UPDATE rounds SET checksum='damaged'")
            with self.assertRaisesRegex(ValueError, "Damaged"):
                t.resume_at(db, CFG, PLAN)

    def test_restart_and_freeze(self):
        args = t.SimpleNamespace(seed=5, workers=1, matches=200, rounds=1,
                                 out=self.root.parent / "new", resume=False, history=None)
        with patch.object(t, "pressure", return_value=False) as busy, \
             patch.object(t, "config", return_value=dict(matches=200)), \
             patch.object(t, "prepare"), patch.object(t, "drafts", return_value=PLAN), \
             patch.object(t, "crossed", synthetic):
            busy.return_value = True
            t.run(args)
            self.assertFalse(args.out.exists())
            busy.return_value = False
            t.run(args)
            report = args.out / "DONE.json"
            self.assertFalse(report.exists())
            args.resume = True
            busy.side_effect = [False, False, True]
            t.run(args)
            busy.side_effect = None
            self.assertFalse(report.exists())
            with patch.object(t, "generation", side_effect=AssertionError):
                t.run(args)
                original = report.read_bytes()
                report.unlink()
                with patch.object(t, "crossed", side_effect=AssertionError):
                    t.run(args)
                self.assertEqual(report.read_bytes(), original)
            final = json.loads(original)
            self.assertEqual(final["training_matches"], 200)
            self.assertEqual(final["evaluation"]["matches"], 160)
            self.assertFalse(final["publication"])


if __name__ == "__main__":
    unittest.main()
