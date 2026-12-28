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
    def test_native_failure_without_stderr(self):
        for code, expected in ((-11, "signal=SIGSEGV"), (131, "exit=131")):
            child = SimpleNamespace(returncode=code, stdout="private data", stderr="")
            with patch.object(sp.subprocess, "run", return_value=child):
                with self.assertRaisesRegex(ValueError, expected) as caught:
                    sp.preview(Path("."), 42)
                self.assertIn("draft preview", str(caught.exception))
                self.assertNotIn("private data", str(caught.exception))
                self.assertIn("<empty>", str(caught.exception))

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

    def test_combat_freezes_tactics_and_rejects_bad_dimensions(self):
        first = [0.123456789] * 32
        center = first + sp.ZERO
        children = list(sp.mutations(center, 4, 150, 2))
        for child in children:
            self.assertEqual(sp.model(child)["schema"], 2)
            self.assertEqual(child[:32], first)
            self.assertNotEqual(child[32:], sp.ZERO)
        self.assertEqual(children[0][32:], [-v for v in children[1][32:]])
        for bad in ([0] * 63, [0] * 65, [0] * 63 + [True], first + [float("inf")] * 32):
            with self.assertRaises(ValueError):
                sp.model(bad)
        with self.assertRaises(ValueError):
            sp.seeds([1, 1], 2)
        with self.assertRaises(ValueError):
            sp.seeds([1, 2], 1)

    def test_combat_reservation_independent_of_team_and_slot_order(self):
        old = sp.matchup(pair(10)[0])
        reordered = sp.matchup(dict(blue_roster="h|g|c|f|a", red_roster="b|e|d|c|a"))
        novel = sp.matchup(pair(10, hero="x")[0])
        self.assertEqual(old, reordered)
        args = SimpleNamespace(out=Path("."), seed=10, pairs=1, holdout_pairs=2)
        pool = [(10, old), (47, novel), (84, reordered), (121, novel)]
        with patch.object(sp, "preview", return_value=pool):
            training, held = sp.combat_plan(args, {old})
            self.assertEqual(training, [(old, 10)])
            self.assertEqual(held, [(novel, 47)])
            self.assertFalse(set(dict(training)) & set(dict(held)))
            args.holdout_pairs = 4
            with self.assertRaisesRegex(ValueError, "fresh drafts"):
                sp.combat_plan(args, {old})

    def test_combat_checkpoint_and_unseen_mirrored_evaluation(self):
        with tempfile.TemporaryDirectory() as d, contextlib.redirect_stdout(io.StringIO()):
            out = Path(d)
            seen = out / "prior.csv"
            seen.write_text("blue_roster,red_roster\na|b|c|d|e,a|f|c|g|h\n")
            args = SimpleNamespace(out=out / "run", seed=10, pairs=1, workers=2, population=2,
                                   generations=1, holdout_pairs=2, resume=False, seen_drafts=seen)
            first = [0.75] * 32
            config = dict(reference=first, seen_sha256=sp.hashlib.sha256(seen.read_bytes()).hexdigest())
            prior = sp.matchup(pair(10)[0])
            fresh = sp.matchup(pair(47, hero="x")[0])
            with patch.object(sp, "configuration", return_value=config), \
                    patch.object(sp, "preview", return_value=[(10, prior), (47, fresh)]):

                def play(jobs):
                    ref = args.out / "reference.json"
                    self.assertTrue(all(b == ref and start == [10] for _, _, b, start, _ in jobs))
                    center = json.loads(jobs[0][1].read_text())
                    self.assertEqual(center, sp.model(first + sp.ZERO))
                    return [pair(10, (1, 0)), pair(10), pair(10)]

                state = sp.initialize(args)
                sp.prepare_combat(args, state)
                sp.train(args, state, play)
                args.resume = True
                resumed = sp.initialize(args)
                sp.prepare_combat(args, resumed)
                self.assertEqual(resumed["history"][0]["selected"], 1)
                self.assertEqual(resumed["history"][0]["weights"][:32], first)
                self.assertNotEqual(resumed["history"][0]["weights"][32:], sp.ZERO)
                with self.assertRaisesRegex(ValueError, "reused combat"):
                    sp.holdout(args, resumed, lambda jobs: [pair(47), pair(47)])

                def evaluate(jobs):
                    model, ref = args.out / "model.json", args.out / "reference.json"
                    self.assertEqual([(a, b, start) for _, a, b, start, _ in jobs],
                                     [(model, ref, [47]), (ref, model, [47])])
                    return [pair(47, hero="x"), pair(47, (1, 0), "x")]

                sp.holdout(args, resumed, evaluate)
                report = json.loads((args.out / "holdout.json").read_text())
                self.assertEqual(report["wins"], 4)
                self.assertEqual(report["seeds"], [47])
                self.assertEqual(report["reserved_drafts"], 1)
                resumed["history"][0]["start"] = [47]
                with self.assertRaisesRegex(ValueError, "Corrupt training plan"):
                    sp.prepare_combat(args, resumed)
                resumed["history"][0]["weights"][0] = 0
                sp.write(args.out / "checkpoint.json", resumed)
                with self.assertRaisesRegex(ValueError, "Modified reference"):
                    sp.initialize(args)
                seen.write_text("")
                with self.assertRaisesRegex(ValueError, "Draft history changed"):
                    sp.prepare_combat(args, resumed)

    def test_crossed_training_swaps_both_assignments_and_keeps_reference(self):
        good,bad=pair(7),pair(7,(1,0))
        self.assertEqual(sp.crossed_score(good,bad),(4,0))
        self.assertEqual(sp.crossed_score(bad,good),(-4,0))
        self.assertEqual(sp.crossed_score(good,good),(0,0))
        with self.assertRaisesRegex(ValueError, "Different crossed"):
            sp.crossed_score(good,pair(7,hero='x'))
        with tempfile.TemporaryDirectory() as d, contextlib.redirect_stdout(io.StringIO()):
            out = Path(d)
            first = [.25]*32 + [-.75]*32
            state = dict(config=dict(reference=first[:32], initial=first),history=[])
            args = SimpleNamespace(out=out, generations=1, seed=7, pairs=1,
                                   training=[(sp.matchup(good[0]),7)], population=2)
            def run(jobs):
                self.assertEqual(len(jobs),6)
                for a,b in zip(jobs[::2],jobs[1::2]):
                    self.assertEqual(a[1:3],b[1:3][::-1])
                    self.assertEqual(a[3:],b[3:])
                    self.assertEqual(a[2],out/'reference.json')
                self.assertEqual(json.loads(jobs[0][1].read_text()),sp.model(first))
                return [good,good,good,bad,bad,good]
            sp.train(args,state,run)
            selected=state['history'][0]
            self.assertEqual(selected['selected'],1)
            self.assertEqual(selected['weights'][:32],first[:32])
            self.assertNotEqual(selected['weights'][32:],first[32:])
