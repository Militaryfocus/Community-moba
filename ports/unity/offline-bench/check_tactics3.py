"""Small real OfflineBench gate. Never play held-out scenarios in CI."""
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import tempfile

import tactics3 as t
import train_selfplay as sp


def main():
    with tempfile.TemporaryDirectory() as tmp, ThreadPoolExecutor(2) as pool:
        out = Path(tmp)
        cfg = t.config(831011, t.MAX_MATCHES, b"[]")
        t.prepare(out, cfg)
        plan = t.drafts(out, 831011, set())
        print("III drafts", {k: len(v) for k, v in plan.items()}, flush=True)
        training, controls = t.history_sets(json.loads(t.encode(t.ledger(plan, set(), set()))))
        future = t.drafts(out, 831012, controls, training)
        sp.require(all(tuple(k) not in training | controls for _, k in future["control"]),
                   "Reused control")
        seed, _ = plan["regular"][0]
        neutral = t.play(out, plan["regular"][:1], False, t.ZERO, t.ZERO, 0)
        ref = str(out / "reference.json")
        original = sp.run_batch(out, ("original", ref, ref, [seed], 1), True)
        sp.require(neutral == original, "Zero residual changed II")
        weights = [3., -2., 2., 1.] * 5
        [(left, right)] = t.crossed(out, pool, plan["banned"][:1], True, [weights], t.ZERO)
        print("III mirror", sp.crossed_score(left, right))
        try:
            t.play(out, plan["regular"][:1], False, [4.] * 20, t.ZERO, 0)
        except ValueError as exc:
            sp.require("bounded role vectors" in str(exc), "Wrong rejection")
        else:
            raise AssertionError("Rejected weights expected")
        print("TACTICS_III_SMOKE_OK games=8")


if __name__ == "__main__":
    main()
