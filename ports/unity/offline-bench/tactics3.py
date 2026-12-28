"""Offline role-aware search. No client export, service management or network."""
import argparse
import csv
import fcntl
import hashlib
import json
import os
from pathlib import Path
import random
import shutil
import sqlite3
import subprocess
import sys
import tempfile
import zlib
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing, contextmanager
from types import SimpleNamespace

import train_selfplay as sp
from train_selfplay import require

ZERO = [0.0] * 20
HISTORY = sp.HERE / "combat-history.csv"
MAX_MATCHES = 1_000_000
BATCH = 100                 # 5 policies x 5 drafts x 4 games
CONTROL = 40
LIVE_SEED = 715023


def encode(value):
    return json.dumps(value, separators=(",", ":"), sort_keys=True, allow_nan=False).encode()


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def config(seed, matches, history):
    require(0 <= seed < 100_000_000 and matches % BATCH == 0 and
            BATCH <= matches <= MAX_MATCHES, "Expected 100..1000000 games in steps of 100")
    args = SimpleNamespace(seed=seed, population=4, pairs=5, picker=True, combat=True,
                           from_combat=True, seen_drafts=HISTORY)
    return dict(base=sp.configuration(args), matches=matches, trainer=digest(Path(__file__).read_bytes()),
                previous=digest(history), python=list(sys.version_info[:3]), publication=False)


def prepare(out, cfg):
    subprocess.run([sys.executable, "-IB", sp.UNITY / "adapt_upgrades.py",
                    sp.DATA / "upgrades.json", out / "upgrades.json"], check=True)
    sp.write(out / "reference.json", sp.model(cfg["base"]["initial"]))


def history_sets(previous):
    require(isinstance(previous, dict) and set(previous) == {"training", "controls"}, "Invalid league history")
    def pairs(name):
        items = previous[name]
        require(isinstance(items, list) and all(isinstance(k, list) and len(k) == 2 and
                all(isinstance(v, str) and len(v.split("|")) == len(set(v.split("|"))) == 5 and all(v.split("|")) and
                    v == "|".join(sorted(v.split("|"))) for v in k) and k == sorted(k)
                for k in items), "Invalid draft history")
        return set(map(tuple, items))
    training, controls = pairs("training"), pairs("controls")
    require(not training.intersection(controls), "Training/control overlap")
    return training, controls


def ledger(plan, trained, controls):
    return dict(training=sorted(trained | {tuple(k) for pool in ("regular", "banned")
                                           for _, k in plan[pool]}),
                controls=sorted(controls | {tuple(k) for _, k in plan["control"]}))


def drafts(out, seed, previous, trained=frozenset()):
    # Reconstruct the reservation even if the Tactics II job hasn't finished.
    rows = list(csv.DictReader(HISTORY.read_text().splitlines()))
    known = {sp.matchup(r) for r in rows}
    allowed = {sp.matchup(r) for r in rows if r["source"] == "combat-training"}
    require(len(known) >= 353 and len(allowed) == 40, "Incomplete II history")
    normal = dict()
    for s, key in sp.preview(out, LIVE_SEED):
        normal.setdefault(key, s)
    taken = known | normal.keys()
    reserved = {}
    for s, key in sp.preview(out, LIVE_SEED + 1_000_000_000, ban=True):
        if key not in taken:
            reserved.setdefault(key, s)
    require(len(reserved) >= CONTROL, "Cannot reserve II controls")
    excluded = (known - allowed) | set(list(reserved)[:CONTROL]) | set(previous)
    # Reserve III controls before admitting additional banned compositions.
    # Training uses the historical training set plus fresh banned drafts.
    public = {}
    for s, key in sp.preview(out, seed):
        if key in allowed and key not in excluded:
            public.setdefault(key, s)
        taken.add(key)
    fresh = {}
    for s, key in sp.preview(out, 1_000_000_000 + seed, ban=True):
        if key not in taken and key not in excluded:
            fresh.setdefault(key, s)
    unseen = [entry for entry in fresh.items() if entry[0] not in trained]
    require(len(public) >= 5 and len(unseen) >= CONTROL and len(fresh) >= CONTROL + 40,
            "Not enough distinct drafts")
    def deck(items):
        return [[s, list(k)] for k, s in items]
    # Leave up to two more fresh control sets untouched for later experiments.
    random.Random(seed).shuffle(unseen)
    reserve = min(3 * CONTROL, len(unseen), len(fresh) - 40)
    held = {k for k, _ in unseen[:reserve]}
    return dict(regular=deck(public.items()), banned=deck((k, s) for k, s in fresh.items() if k not in held),
                control=deck(unseen[:CONTROL]))


def schedule(plan, seed, g):
    banned = g % 4 != 0
    turn = g - g // 4 - 1 if banned else g // 4
    deck = plan["banned" if banned else "regular"]
    # Re-shuffle full groups of five each epoch, never duplicate a draft in a round.
    epoch, group = divmod(turn, len(deck) // 5)
    order = deck.copy()
    random.Random((seed << 32) + 2 * epoch + int(banned)).shuffle(order)
    return banned, order[5 * group:5 * group + 5]


def play(out, batch, banned, a, b, slot):
    ids = [s for s, _ in batch]
    ref = str(out / "reference.json")
    path = out / f"roles-{slot}.json"
    sp.write(path, [a, b])
    result = sp.bench(out, ids, len(ids), True, RUBEZH_POLICY_A=ref, RUBEZH_POLICY_B=ref,
                      RUBEZH_EXPERIMENT_BAN=str(int(banned)), RUBEZH_ROLE_POLICY=str(path))
    rows = sp.parse(result.stdout, ids, len(ids))
    markers = [line.split()[1:] for line in result.stderr.splitlines() if line.startswith("ROLE3 ")]
    require(len(markers) == len(rows), "Role policy missing. Rebuild OfflineBench")
    calls = [0, 0]
    for i, (row, marker) in enumerate(zip(rows, markers)):
        s, leg, team, left, right = map(int, marker)
        require((s, leg, team) == (ids[i // 2], i % 2, i % 2) and
                list(sp.matchup(row)) == batch[i // 2][1], "Role side or draft mismatch")
        calls[0] += left
        calls[1] += right
    require(min(calls) > 0, "Role decisions never reached")
    return rows


def crossed(out, pool, batch, banned, candidates, foe):
    jobs = [(a, b) for c in candidates for a, b in ((c, foe), (foe, c))]
    def run(job):
        i, (a, b) = job
        return play(out, batch, banned, a, b, i)
    results = list(pool.map(run, enumerate(jobs)))
    return list(zip(results[::2], results[1::2]))


def pressure(path):
    available = next(int(line.split()[1]) for line in Path("/proc/meminfo").read_text().splitlines()
                     if line.startswith("MemAvailable:"))
    return (max(os.getloadavg()[:2]) >= 5 or available < 6 * 1024**2 or
            shutil.disk_usage(path).free < 15 * 1024**3 or os.statvfs(path).f_favail < 50_000)


@contextmanager
def locked(path, resume):
    if not resume:
        path.mkdir(mode=0o700, parents=True, exist_ok=False)
    require(path.is_dir() and not path.is_symlink() and path.stat().st_uid == os.getuid()
            and path.stat().st_mode & 0o077 == 0, "Use a private state directory")
    with (path / "league.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        db_path = path / "league.sqlite3"
        require(db_path.is_file() == resume and not db_path.is_symlink(), "Invalid state")
        with closing(sqlite3.connect(db_path)) as db:
            db.execute("PRAGMA synchronous=FULL")
            page = db.execute("PRAGMA page_size").fetchone()[0]
            pages = (12 << 20) // page
            require(db.execute(f"PRAGMA max_page_count={pages}").fetchone()[0] == pages,
                    "League DB exceeds 12 MiB")
            yield db


def initialize(db, cfg, plan):
    with db:
        db.execute("BEGIN IMMEDIATE")
        db.execute("CREATE TABLE setup(config BLOB, plan BLOB)")
        db.execute("INSERT INTO setup VALUES (?,?)", (encode(cfg), encode(plan)))
        db.execute("CREATE TABLE rounds(g INTEGER PRIMARY KEY, payload BLOB, checksum TEXT)")
        db.execute("CREATE TABLE final(id INTEGER PRIMARY KEY CHECK(id=1), payload BLOB, checksum TEXT)")


def unpack(row):
    raw, checksum = row
    require(digest(raw) == checksum, "Damaged checkpoint")
    return json.loads(zlib.decompress(raw))


def record(db, g):
    row = db.execute("SELECT payload,checksum FROM rounds WHERE g=?", (g,)).fetchone()
    require(row is not None, "Missing generation")
    item = unpack(row)
    require(item["generation"] == g and len(item["weights"]) == 20 and
            all(-3 <= x <= 3 for x in item["weights"]), "Invalid checkpoint")
    return item


def append(db, g, payload):
    raw = zlib.compress(encode(payload))
    with db:
        if g is None:
            db.execute("INSERT INTO final VALUES (1,?,?)", (raw, digest(raw)))
        else:
            db.execute("INSERT INTO rounds VALUES (?,?,?)", (g, raw, digest(raw)))


def resume_at(db, cfg, plan):
    require(db.execute("SELECT config,plan FROM setup").fetchall() == [(encode(cfg), encode(plan))],
            "Configuration or draft history changed")
    n, lo, hi = db.execute("SELECT count(*),min(g),max(g) FROM rounds").fetchone()
    require(n * BATCH <= cfg["matches"] and (not n or (lo == 0 and hi == n - 1)),
            "Non-contiguous history")
    require(n * BATCH == cfg["matches"] or not db.execute("SELECT id FROM final").fetchone(),
            "Final evaluation already started")
    return n, record(db, n - 1)["weights"] if n else ZERO


def rival(seed, g):
    if g % 3 == 0:
        return None
    if g % 3 == 1:
        return g - 1
    return random.Random(seed + g).randrange(g - 1)


def audit(db, plan, seed, generations):
    """One linear replay of selection before evaluation, never a replay per batch."""
    center = ZERO
    for g in range(generations):
        rec = record(db, g)
        results = rec["outcomes"]
        require(len(results) == 5 and all(len(row) == 20 and all(x in (-1, 0, 1) for x in row)
                                         for row in results), "Incomplete scores")
        scores = [[sum(row), -row.count(0)] for row in results]
        pick = scores.index(max(scores))
        center = [center, *sp.mutations(center, 4, seed, g)][pick]
        require(rec["weights"] == center and rec["selected"] == pick and rec["scores"] == scores and
                rec["opponent"] == rival(seed, g) and rec["seeds"] == [s for s, _ in schedule(plan, seed, g)[1]],
                "Invalid selection history")
    return center


def generation(db, out, pool, plan, seed, g, center):
    opponent = rival(seed, g)
    foe = ZERO if opponent is None else record(db, opponent)["weights"]
    banned, batch = schedule(plan, seed, g)
    choices = [center, *sp.mutations(center, 4, seed, g)]
    games = crossed(out, pool, batch, banned, choices, foe)
    scores = [sp.crossed_score(left, right) for left, right in games]
    selected = max(range(5), key=scores.__getitem__)
    # Store only outcomes, not a million redundant CSV rows. The setup table
    # pins the ordered drafts and simulator needed to reproduce each round.
    outcomes = [[sp.outcome(r, rev) for rev, rows in enumerate(pair) for r in rows] for pair in games]
    item = dict(generation=g, opponent=opponent, selected=selected, scores=scores,
                weights=choices[selected], outcomes=outcomes, seeds=[s for s, _ in batch])
    append(db, g, item)
    return choices[selected]


def finish(db, out, pool, plan, center, matches):
    # The target is immutable and the final generation committed before evaluation.
    row = db.execute("SELECT payload,checksum FROM final").fetchone()
    if row:
        result = unpack(row)
        require(result["role_weights"] == center and result["training_matches"] == matches and
                result["control"] == plan["control"] and result["publication"] is False,
                "Invalid final report")
        return result
    scenarios = []
    for i in range(0, CONTROL, 5):
        if pressure(out):
            return None
        batch = plan["control"][i:i+5]
        [(left, right)] = crossed(out, pool, batch, True, [center], ZERO)
        sp.crossed_score(left, right)
        scenarios.extend((left[j:j+2], right[j:j+2]) for j in range(0, len(left), 2))
    report = dict(training_matches=matches, publication=False, role_weights=center,
                  evaluation=sp.evaluate(scenarios), control=plan["control"])
    append(db, None, report)
    return report


def run(args):
    require(args.workers in (1, 2) and 1 <= args.rounds <= 10_000, "Invalid process limits")
    history = args.history.read_bytes() if args.history else encode(dict(training=[], controls=[]))
    trained, controls = history_sets(json.loads(history))
    cfg = config(args.seed, args.matches, history)
    path = args.out.absolute()
    require(not path.resolve().is_relative_to(sp.UNITY.parents[1].resolve()), "Use a directory outside the repo")
    if pressure(path if path.exists() else path.parent):
        print("DEFER: host pressure")
        return
    with locked(path, args.resume) as db, tempfile.TemporaryDirectory(dir=path) as temp:
        out = Path(temp)
        prepare(out, cfg)
        plan = drafts(out, args.seed, controls, trained)
        if not args.resume:
            initialize(db, cfg, plan)
        elif not db.execute("SELECT name FROM sqlite_master WHERE type='table'").fetchone():
            require(not (path / "ledger.json").exists() and not (path / "DONE.json").exists(),
                    "Lost league state")
            initialize(db, cfg, plan)
        n, center = resume_at(db, cfg, plan)
        sp.write(path / "ledger.json", ledger(plan, trained, controls))
        end = args.matches // BATCH
        print("Draft counts", {k: len(v) for k, v in plan.items()}, flush=True)
        with ThreadPoolExecutor(args.workers) as pool:
            for g in range(n, min(end, n + args.rounds)):
                if pressure(out):
                    print("DEFER: host pressure")
                    return
                center = generation(db, out, pool, plan, args.seed, g, center)
                n = g + 1
                print(f"generation={n} matches={BATCH*n}", flush=True)
            if n == end:
                require(audit(db, plan, args.seed, n) == center, "Final weights differ")
                report = finish(db, out, pool, plan, center, args.matches)
                if report is None:
                    print("DEFER: evaluation pending")
                    return
                sp.write(path / "DONE.json", report)
                print("DONE", report["evaluation"], flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--matches", type=int, required=True)
    parser.add_argument("--rounds", type=int, default=2, help="Max generations this invocation")
    parser.add_argument("--workers", type=int, default=1)
    parser.add_argument("--seed", type=int, default=831011)
    origin = parser.add_mutually_exclusive_group(required=True)
    origin.add_argument("--first", action="store_true", help="First III experiment only")
    origin.add_argument("--history", type=Path, help="Previous III ledger.json")
    parser.add_argument("--resume", action="store_true")
    run(parser.parse_args())
