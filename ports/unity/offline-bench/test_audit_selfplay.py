import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

import train_selfplay as sp


def pair(seed, winners=(0, 1), hero="a"):
    return sp.parse("seed,pair_leg,winner,timeout,duration_s,blue_roster,red_roster\n"
                    f"{seed},0,{winners[0]},0,610,{hero}|b|c|d|e,a|f|c|g|h\n"
                    f"{seed},1,{winners[1]},0,700,a|f|c|g|h,{hero}|b|c|d|e\n", seed, 1)


class SelfPlayTest(unittest.TestCase):
    def test_seeded_mutations_and_policy_bounds(self):
        candidates = list(sp.mutations(sp.ZERO, 4, 148, 0))
        self.assertEqual(candidates, list(sp.mutations(sp.ZERO, 4, 148, 0)))
        self.assertNotEqual(candidates, list(sp.mutations(sp.ZERO, 4, 148, 1)))
        self.assertEqual(candidates[0], [-x for x in candidates[1]])
        for weights in sp.mutations([3.0]*32, 4, 148, 1):
            self.assertEqual(sp.model(weights)["schema"], 1)
        for bad in ([True]*32, [0]*31, [float("nan")]*32, [4]*32):
            with self.assertRaises(ValueError):
                sp.model(bad)

    def test_crossover_corrects_roster_and_side_and_ignores_clock(self):
        good, bad = pair(100), pair(100, (1, 0))
        self.assertEqual(sp.evaluate([(good, good)])["wins"], 2)
        self.assertEqual(sp.evaluate([(good, bad)])["wins"], 4)
        self.assertEqual(sp.evaluate([(bad, good)])["losses"], 4)
        good[1]["timeout"] = "1"
        self.assertEqual(sp.score(good), (1, -1))
        metrics = sp.evaluate([(good, bad)])
        self.assertEqual(metrics["by_side"]["red"], dict(wins=1, losses=0, timeouts=1))
        self.assertEqual(metrics["better_seeds"], 1)

    def test_incomplete_pairs_and_stale_bench_rejected(self):
        with self.assertRaises(ValueError):
            sp.parse("seed,pair_leg\n1,0\n", 1, 1)
        with patch.object(sp.subprocess, "run", return_value=SimpleNamespace(returncode=0, stderr="")):
            with self.assertRaisesRegex(ValueError, "activation"):
                sp.run_batch(Path("."), ("unused", "baseline", "baseline", 10, 1))

    @patch.object(sp, "configuration", return_value={"fingerprint": "fixture"})
    def test_resume_before_first_completed_generation(self, _):
        with tempfile.TemporaryDirectory() as d:
            out = Path(d)
            args = SimpleNamespace(out=out, workers=1, seed=10, pairs=1, population=2, generations=1,
                                   resume=False, holdout_pairs=0)
            state = sp.initialize(args)
            with self.assertRaisesRegex(RuntimeError, "worker stopped"):
                sp.train(args, state, unittest.mock.Mock(side_effect=RuntimeError("worker stopped")))
            self.assertTrue((out / "candidate-1.json").exists())
            args.resume = True
            recovered = sp.initialize(args)
            self.assertEqual(recovered["history"], [])
            self.assertFalse((out / "model.json").exists())
            with contextlib.redirect_stdout(io.StringIO()):
                sp.train(args, recovered, lambda jobs: [pair(10) for _ in jobs])
            self.assertEqual(len(json.loads((out / "checkpoint.json").read_text())["history"]), 1)

    @patch.object(sp, "configuration", return_value={"fingerprint": "fixture"})
    def test_training_resume_and_holdout_isolation(self, _):
        with tempfile.TemporaryDirectory() as d, contextlib.redirect_stdout(io.StringIO()):
            out = Path(d)
            args = SimpleNamespace(out=out, workers=2, seed=10, pairs=1, population=2, generations=1,
                                   resume=False, holdout_pairs=2)
            state = sp.initialize(args)

            def play(jobs):
                self.assertEqual(len(jobs), 3)
                return [pair(seed, (0, 1) if i == 2 else (1, 0))
                        for i, (_, _, _, seed, _) in enumerate(jobs)]

            sp.train(args, state, play)
            args.resume = True
            args.generations = 2
            resumed = sp.initialize(args)
            sp.train(args, resumed, play)
            self.assertEqual(resumed["history"][1]["opponent"], 0)
            model = (out / "model.json").read_bytes()
            sp.train(args, state, play)
            self.assertEqual((out / "model.json").read_bytes(), model)
            self.assertNotEqual(json.loads(model)["weights"], sp.ZERO)

            def evaluate(jobs):
                return [pair(seed, hero="a" if seed == 1000000010 else "x")
                        for _, _, _, seed, _ in jobs]

            sp.write(out / "frozen.json", 2)
            sp.holdout(args, state, evaluate)
            report = json.loads((out / "holdout.json").read_text())
            self.assertEqual(report["seeds"], [1000000047])
            self.assertEqual(report["discarded_seeds"], 1)
            self.assertEqual((out / "model.json").read_bytes(), model)
            with self.assertRaisesRegex(ValueError, "final evaluation"):
                sp.initialize(args)
            with self.assertRaisesRegex(ValueError, "Incompatible"):
                with patch.object(sp, "configuration", return_value={}):
                    sp.initialize(args)
