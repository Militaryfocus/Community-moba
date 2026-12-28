#!/usr/bin/env bash
# One bounded batch. Keep checkpoints outside the repository and public APK channel.
set -euo pipefail
cd "$(dirname "$0")/../../.."
: "${STATE_DIRECTORY:?Set STATE_DIRECTORY to a private, persistent output directory}"
mkdir -p "$STATE_DIRECTORY"
exec 9>"$STATE_DIRECTORY/training.lock"
flock -n 9 || exit 0
run="$STATE_DIRECTORY/arena-v1"
test ! -f "$run/holdout.json" || exit 0
done_count=0
resume=()
if [[ -f "$run/checkpoint.json" ]]; then
    done_count=$(python3 -c 'import json,sys; print(len(json.load(open(sys.argv[1]))["history"]))' "$run/checkpoint.json")
    resume=(--resume)
fi
# Two generations per invocation. Freeze after 20, including on an interrupted final evaluation.
next=$((done_count + 2))
holdout=0
if ((next >= 20)); then next=20; holdout=80; fi
exec python3 ports/unity/offline-bench/train_selfplay.py --picker --seed 7123 --population 4 \
    --workers 2 --pairs 4 --generations "$next" --holdout-pairs "$holdout" --out "$run" "${resume[@]}"
