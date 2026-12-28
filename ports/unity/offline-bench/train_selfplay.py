"""Mirrored evolution of Arena's tactical and combat neurons. Offline only, stdlib Python 3."""
import argparse
import csv
import hashlib
import io
import json
import math
import os
import random
import signal
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from audit_paired import summarize

HERE = Path(__file__).resolve().parent
UNITY = HERE.parent
DATA = UNITY.parents[1] / "data/balance"
MAP = UNITY / "Art/Map/arena_three_lane.json"
BENCH = HERE / "bin/Release/net8.0/OfflineBench.dll"
ZERO = [0.0] * 32


def require(condition, message):
    if not condition:
        raise ValueError(message)


def model(weights):
    require(isinstance(weights, list) and len(weights) in (32, 64) and
            all(type(v) in (float, int) and -3 <= v <= 3 for v in weights), "Invalid policy weights")
    return {"schema": len(weights) // 32, "weights": weights}


def write(path, obj):
    text = json.dumps(obj, sort_keys=True, allow_nan=False, separators=(",", ":")) + "\n"
    with tempfile.NamedTemporaryFile("w", dir=path.parent, delete=False) as tmp:
        tmp.write(text)
    os.replace(tmp.name, path)


def mutations(center, count, seed, generation):
    """Antithetic sampling around the incumbent with a decaying exploration radius."""
    # For combat, only mutate the new half. Preserve A without rounding it.
    prefix, center = center[:-32], center[-32:]
    rng = random.Random((seed << 32) + generation)
    scale = max(.08, .45 * .95 ** generation)
    for _ in range(count // 2):
        noise = [rng.gauss(0, scale) for _ in center]
        for sign in (1, -1):
            yield prefix + [round(max(-3, min(3, w + sign * d)), 7) for w, d in zip(center, noise)]


def seeds(start, pairs):
    if isinstance(start, list):
        require(len(start) == len(set(start)) == pairs, "Bad planned seeds")
        return start
    return [start + 37 * j for j in range(pairs)]


def parse(text, start, pairs):
    rows = list(csv.DictReader(io.StringIO(text)))
    keys = [(int(r["seed"]), int(r["pair_leg"])) for r in rows]
    require(keys == [(seed, leg) for seed in seeds(start, pairs) for leg in range(2)], "Unexpected match order")
    require(all(None not in row and None not in row.values() for row in rows), "Incomplete CSV")
    summarize(rows)  # checks swaps, winners, duration, unique heroes and both legs
    return rows


def matchup(row):
    # A preferred hero may swap slots in DraftMatch. Compare identities, not slot order.
    return tuple(sorted("|".join(sorted(row[k].split("|"))) for k in ("blue_roster", "red_roster")))


def outcome(row, reverse=False):
    if int(row["timeout"]):
        return 0
    side = int(row["pair_leg"]) ^ int(reverse)
    return 1 if int(row["winner"]) == side else -1


def score(rows):
    # Core wins first. No bonus for farming kills or winning by the clock.
    return (sum(outcome(r) for r in rows), -sum(int(r["timeout"]) for r in rows))


def bench(out, start, pairs, picker, **options):
    env = {k: v for k, v in os.environ.items() if not k.startswith("RUBEZH_")}
    env.update(RUBEZH_PAIRED_ROSTERS="1", RUBEZH_MAP_LAYOUT=str(MAP),
               RUBEZH_BOT_PILOT="opening", **options)
    if picker:
        env.update(RUBEZH_PICKER_DRAFT="1", RUBEZH_PICKER_SEEDED="1")
    planned = seeds(start, pairs)
    if isinstance(start, list):
        env["RUBEZH_SELFPLAY_SEEDS"] = ",".join(map(str, planned))
    # CoreCLR reserves a large anonymous memfd for W^X. Linux applies RLIMIT_FSIZE
    # to this too. Keep the trainer's soft limit for CSV and checkpoint writes.
    prefix = []
    if env.pop("ARENA_CORECLR_FSIZE", "") == "1":
        prefix = ["/usr/bin/prlimit", "--fsize=unlimited:unlimited", "--"]
    result = subprocess.run([*prefix, env.get("DOTNET", "dotnet"), BENCH, DATA, str(2 * pairs),
                             out / "upgrades.json", str(planned[0])], env=env, text=True,
                            capture_output=True, timeout=300 * pairs)
    if result.returncode:
        # A native loader failure may terminate before .NET writes stderr.
        code = result.returncode
        reason = "exit=" + str(code)
        if code < 0:
            try:
                reason += " signal=" + signal.Signals(-code).name
            except ValueError:
                pass
        phase = "draft preview" if options.get("RUBEZH_SELFPLAY_PREVIEW") == "1" else "match"
        details = (result.stderr or "").strip()[-1500:] or "<empty>"
        raise ValueError(f"Benchmark failed ({phase}, {reason}, stdout_chars={len(result.stdout or '')}): {details}")
    return result


def run_batch(out, job, picker=False, ban=False):
    name, a, b, start, pairs = job
    require(1 <= pairs <= 54, "Bench limit exceeded")
    options = {"RUBEZH_EXPERIMENT_BAN":"1"} if ban else {}
    result = bench(out, start, pairs, picker, RUBEZH_POLICY_A=str(a), RUBEZH_POLICY_B=str(b), **options)
    require(f"SELFPLAY_V1 pairs={pairs}" in result.stderr.splitlines(),
            "Missing policy activation. Rebuild OfflineBench in Release mode")
    rows = parse(result.stdout, start, pairs)
    (out / f"{name}.csv").write_text(result.stdout)
    return rows


def preview(out, start, ban=False):
    options = {"RUBEZH_EXPERIMENT_BAN":"1"} if ban else {}
    rows = csv.DictReader(io.StringIO(bench(out, start, 1, True, RUBEZH_SELFPLAY_PREVIEW="1", **options).stdout))
    drafts = [(int(r["seed"]), matchup(r)) for r in rows]
    require([s for s, _ in drafts] == seeds(start, 4096), "Invalid draft preview")
    return drafts


def combat_plan(args, seen):
    # All previously unseen compositions are held back. The picker is the same
    # C# code as in the actual game. No matches or model comparisons run here.
    training, holdout = {}, {}
    for seed, roster in preview(args.out, args.seed):
        if roster in seen:
            training.setdefault(roster, seed)
    for seed, roster in preview(args.out, args.seed + 1_000_000_000):
        if roster not in seen:
            holdout.setdefault(roster, seed)
    require(len(training) >= args.pairs, "Too few known training drafts")
    require(len(holdout) >= args.holdout_pairs // 2,
            f"Only {len(holdout)} fresh drafts. Use --holdout-pairs <= {2 * len(holdout)}")
    print(f"combat training_drafts={len(training)} reserved_drafts={len(holdout)}", flush=True)
    return list(training.items()), list(holdout.items())


def planned_training(args, g):
    return [args.training[(g * args.pairs + k) % len(args.training)] for k in range(args.pairs)]


def crossed_score(direct, reverse):
    require(len(direct) == len(reverse) and all(
        all(a[k] == b[k] for k in ("seed", "pair_leg", "blue_roster", "red_roster"))
        for a,b in zip(direct, reverse)), "Different crossed drafts")
    a,b = score(direct),score(reverse)
    return (a[0]-b[0], a[1]+b[1])


def train(args, state, run):
    out, history = args.out, state["history"]
    prefix = state["config"].get("reference", [])
    cross = "initial" in state["config"]
    for g in range(len(history), args.generations):
        center = history[-1]["weights"] if history else state["config"].get("initial", prefix + ZERO)
        # Same opponent and scenarios across all mutations and the incumbent.
        # Alternate self-play with the original AI and older snapshots.
        opponent = None if g % 3 == 0 else (g - 1 if g % 3 == 1 else g // 2 - 1)
        foe = out / "reference.json" if prefix else "baseline"
        if opponent is not None:
            foe = out / "opponent.json"
            write(foe, model(history[opponent]["weights"]))
        strategies = [center, *mutations(center, args.population, args.seed, g)]
        start = args.seed + 37 * g * args.pairs
        if prefix:
            start = [seed for _, seed in planned_training(args, g)]
        jobs = []
        for i, weights in enumerate(strategies):
            path = out / f"candidate-{i}.json"
            write(path, model(weights))
            jobs.append((f"g{g:05d}-{i}", path, foe, start, args.pairs))
            if cross:
                jobs.append((f"g{g:05d}-{i}-reverse", foe, path, start, args.pairs))
        games = run(jobs)
        require(len(games) == len(jobs), "Incomplete generation")
        drafts = [matchup(row) for row in games[0][::2]]
        require(all([matchup(row) for row in rows[::2]] == drafts for rows in games), "Mixed drafts")
        if prefix:
            require(drafts == [r for r, _ in planned_training(args, g)], "Training draft escaped plan")
        scores = ([crossed_score(d, r) for d, r in zip(games[::2],games[1::2])] if cross
                  else [score(rows) for rows in games])
        selected = max(range(len(scores)), key=scores.__getitem__)  # ties retain incumbent
        rec = dict(generation=g, start=start, opponent=opponent, scores=scores,
                   selected=selected, weights=strategies[selected], matchups=drafts)
        history.append(rec)
        write(out / "checkpoint.json", state)
        write(out / "model.json", model(rec["weights"]))
        print(f"generation={g + 1} opponent={opponent} scores={scores} selected={selected}", flush=True)


def evaluate(scenarios):
    """Each seed covers both policy assignments for both legs. Count that seed once."""
    sides = {color: dict(wins=0, losses=0, timeouts=0) for color in ("blue", "red")}
    margins = []
    for direct, reverse in scenarios:
        margin = 0
        for swapped, rows in enumerate((direct, reverse)):
            for row in rows:
                side = ("blue", "red")[int(row["pair_leg"]) ^ swapped]
                reward = outcome(row, swapped)
                sides[side][{1: "wins", -1: "losses", 0: "timeouts"}[reward]] += 1
                margin += reward
        margins.append(margin)
    good, bad = sum(v > 0 for v in margins), sum(v < 0 for v in margins)
    n = good + bad
    p = min(1., 2 * sum(math.comb(n, k) for k in range(min(good, bad) + 1)) / (2 ** n))
    return dict(by_side=sides, matches=4 * len(scenarios), pairs=2 * len(scenarios),
                wins=sum(s["wins"] for s in sides.values()),
                losses=sum(s["losses"] for s in sides.values()),
                timeouts=sum(s["timeouts"] for s in sides.values()),
                better_seeds=good, worse_seeds=bad, tied_seeds=len(scenarios) - n,
                sign_test_two_sided_p=round(p, 8))


def holdout(args, state, run):
    out = args.out
    frozen = out / "model.json"
    excluded = {tuple(m) for record in state["history"] for m in record["matchups"]}
    combat = "reference" in state["config"]
    reference = out / "reference.json" if combat else "baseline"
    target = args.holdout_pairs // 2
    accepted, used, offset = [], [], 0
    while len(accepted) < target:
        # Parallel chunks with disjoint seeds. Selection only tests roster identity.
        needed = target - len(accepted)
        chunk = min(54, max(1, math.ceil(2 * needed / args.workers)))
        jobs = []
        for i in range(0, needed, chunk):
            start = 1_000_000_000 + args.seed + 37 * (offset + i)
            size = min(chunk, needed - i)
            if combat:
                start = [s for _, s in args.held[i:i + size]]
            for side, (a, b) in enumerate(((frozen, reference), (reference, frozen))):
                jobs.append((f"eval-{seeds(start, size)[0]}-{side}", a, b, start, size))
        results = run(jobs)
        for direct, reverse in zip(results[::2], results[1::2]):
            for i in range(0, len(direct), 2):
                left, right = direct[i], reverse[i]
                require(all(left[k] == right[k] for k in ("seed", "blue_roster", "red_roster")),
                        "Holdout policy assignments used different rosters")
                key = matchup(left)
                if combat:
                    require(key not in excluded and (key, int(left["seed"])) == args.held[len(accepted)],
                            "Invalid or reused combat holdout draft")
                if key not in excluded:
                    excluded.add(key)
                    accepted.append((direct[i:i + 2], reverse[i:i + 2]))
                    used.append(int(left["seed"]))
        offset += needed
        require(offset <= target * 20, "Not enough distinct held-out matchups")
    result = evaluate(accepted)
    result.update(seeds=used, discarded_seeds=offset - target,
                  model_sha256=hashlib.sha256(frozen.read_bytes()).hexdigest(),
                  training_matches=len(state["history"]) * (args.population + 1) * args.pairs * (4 if "initial" in state["config"] else 2))
    if combat:
        result.update(reference_sha256=hashlib.sha256(reference.read_bytes()).hexdigest(),
                      training_drafts=len(args.training), reserved_drafts=len(args.held))
    write(out / "holdout.json", result)
    print(json.dumps(result, sort_keys=True), flush=True)


def configuration(args):
    # The binary, arena, balance and trainer must all match before a resume.
    digest = hashlib.sha256()
    for path in (BENCH, MAP, UNITY / "adapt_upgrades.py", HERE / "audit_paired.py",
                 Path(__file__), *sorted(DATA.glob("*.json"))):
        digest.update(path.name.encode())
        content = path.read_bytes()
        if path.name == "bot.json":
            # The bundled client weights are explicitly overridden by A/B in every match.
            rules = json.loads(content)
            rules.pop("self_play", None)
            rules.pop("self_play_combat", None)
            content = json.dumps(rules, sort_keys=True).encode()
        digest.update(hashlib.sha256(content).digest())
    config = dict(seed=args.seed, population=args.population, pairs=args.pairs,
                  fingerprint=digest.hexdigest(), picker=args.picker)
    if args.combat:
        reference = json.loads((DATA / "bot.json").read_text())["self_play"]
        require(reference["schema"] == 1 and model(reference["weights"])["schema"] == 1, "Expected model A")
        config.update(reference=reference["weights"], seen_sha256=hashlib.sha256(args.seen_drafts.read_bytes()).hexdigest())
        if getattr(args, "from_combat", False):
            initial = json.loads((DATA / "bot.json").read_text())["self_play_combat"]
            require(initial == model(initial["weights"]) and initial["schema"] == 2 and
                    initial["weights"][:32] == reference["weights"], "Invalid combat baseline")
            config.update(initial=initial["weights"])
    return config


def initialize(args):
    out = args.out
    config = configuration(args)
    if not args.resume:
        out.mkdir(parents=True, exist_ok=True)
        require(not any(out.iterdir()), "Use an empty output directory or --resume")
        checkpoint = {"config": config, "history": []}
        # A failed adapter or worker can leave files even before the first score.
        write(out / "checkpoint.json", checkpoint)
        return checkpoint
    checkpoint = json.loads((out / "checkpoint.json").read_text())
    require(checkpoint["config"] == config, "Incompatible seed, training settings, code or data")
    history = checkpoint["history"]
    require(isinstance(history, list) and len(history) <= args.generations, "Cannot rewind generation count")
    for g, rec in enumerate(history):
        expected = 2 if "reference" in config else 1
        require(rec["generation"] == g and len(rec["matchups"]) == args.pairs and
                model(rec["weights"])["schema"] == expected, "Malformed checkpoint")
        if expected == 2:
            require(rec["weights"][:32] == config["reference"], "Modified reference weights")
        else:
            require(rec["start"] == args.seed + 37 * g * args.pairs, "Bad training seed")
    if (out / "frozen.json").exists():
        require(len(history) == args.generations and not (out / "holdout.json").exists()
                and json.loads((out / "frozen.json").read_text()) == args.holdout_pairs,
                "This experiment has entered final evaluation. Do not retrain on held-out results")
    if history:
        write(out / "model.json", model(history[-1]["weights"]))
    return checkpoint


def prepare_combat(args, state):
    raw = args.seen_drafts.read_bytes()
    require(hashlib.sha256(raw).hexdigest() == state["config"]["seen_sha256"], "Draft history changed")
    seen = {matchup(r) for r in csv.DictReader(io.StringIO(raw.decode()))}
    if "initial" in state["config"]:
        # Never fit a policy on previous control games. Keep all normal picker
        # drafts out of the independent banned-hero control.
        allowed = {matchup(r) for r in csv.DictReader(io.StringIO(raw.decode()))
                   if r["source"] == "combat-training"}
        require(len(seen) >= 313 and len(allowed) == 40, "Incomplete combat history")
        training, held = {}, {}
        for seed, roster in preview(args.out,args.seed):
            seen.add(roster)
            if roster in allowed:
                training.setdefault(roster,seed)
        for seed, roster in preview(args.out,args.seed+1_000_000_000,ban=True):
            if roster not in seen:
                held.setdefault(roster,seed)
        require(len(training) >= args.pairs and len(held) >= args.holdout_pairs//2,
                "Not enough distinct combat drafts")
        args.training,args.held = list(training.items()),list(held.items())
    else:
        args.training, args.held = combat_plan(args, seen)
    for g, rec in enumerate(state["history"]):
        plan = planned_training(args, g)
        require(rec["start"] == [s for _, s in plan] and
                rec["matchups"] == [list(r) for r, _ in plan], "Corrupt training plan")
    write(args.out / "reference.json", model(state["config"].get("initial",state["config"]["reference"])))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--seed", type=int, default=148)
    parser.add_argument("--generations", type=int, default=3, help="Total including completed generations")
    parser.add_argument("--workers", type=int, default=2)
    parser.add_argument("--population", type=int, default=4, help="Even mutant count, plus incumbent")
    parser.add_argument("--pairs", type=int, default=2, help="Per candidate per generation")
    parser.add_argument("--holdout-pairs", type=int, default=24, help="Even, two paired tests per seed. 0 defers evaluation")
    parser.add_argument("--picker", action="store_true", help="Use the Unity hero selection draft")
    parser.add_argument("--combat", action="store_true", help="Freeze bundled A and train 32 combat weights on picker drafts")
    parser.add_argument("--from-combat", action="store_true",
                        help="Start a fresh four-way experiment from bundled tactics II")
    parser.add_argument("--seen-drafts", type=Path, help="Combat draft history CSV, defaults to #149")
    parser.add_argument("--resume", action="store_true")
    args = parser.parse_args()
    args.out = args.out.resolve()
    if args.from_combat:
        args.combat = True
        args.seen_drafts = args.seen_drafts or HERE/"combat-history.csv"
    require(not args.seen_drafts or args.combat, "--seen-drafts requires --combat")
    if args.combat:
        args.picker = True
        args.seen_drafts = args.seen_drafts or HERE / "arena149-drafts.csv"
    require(0 <= args.seed < 100_000_000 and 1 <= args.generations <= 100_000, "Bad seed or generation count")
    require(1 <= args.workers <= 32 and 1 <= args.pairs <= 54, "Expected 1..32 workers, 1..54 pairs")
    require(2 <= args.population <= 128 and args.population % 2 == 0, "Expected 2..128 even mutants")
    require(0 <= args.holdout_pairs <= 2048 and args.holdout_pairs % 2 == 0, "Expected 0..2048 even holdout pairs")
    state = initialize(args)
    subprocess.run([sys.executable, UNITY / "adapt_upgrades.py", DATA / "upgrades.json",
                    args.out / "upgrades.json"], check=True)
    if args.combat:
        prepare_combat(args, state)
    with ThreadPoolExecutor(max_workers=args.workers) as pool:
        def run(jobs):
            return list(pool.map(lambda job: run_batch(args.out, job, args.picker, args.from_combat and job[0].startswith("eval-")), jobs))

        train(args, state, run)
        if args.holdout_pairs:
            write(args.out / "frozen.json", args.holdout_pairs)
            holdout(args, state, run)


if __name__ == "__main__":
    main()
