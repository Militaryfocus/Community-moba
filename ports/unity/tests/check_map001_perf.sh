#!/usr/bin/env bash
# Deterministic managed-simulation allocations / load soak; NOT Android FPS.
set -euo pipefail
repo=$(cd -- "$(dirname -- "$0")/../../.." && pwd)
cd "$repo"
dotnet=${DOTNET:-dotnet}
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
mode=${1:-fast}
case "$mode" in
  fast) pace=0 ;;
  paced) pace=1 ;;
  *) echo 'Usage: check_map001_perf.sh [fast|paced]' >&2; exit 2 ;;
esac
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
python3 ports/unity/adapt_upgrades.py data/balance/upgrades.json "$tmp/upgrades.json"
export RUBEZH_MAP_LAYOUT="$repo/ports/unity/Art/Map/arena_three_lane.json"
export RUBEZH_PAIRED_ROSTERS=1 RUBEZH_BOT_PILOT=opening RUBEZH_AUTHORITY_QA=0
export RUBEZH_RATIBOR_OPENING=0 RUBEZH_BASELINE_BOTS=0
unset RUBEZH_MATCHUP RUBEZH_REPLAY_AUDIT RUBEZH_LANE_AUDIT RUBEZH_HERO_TELEMETRY
run() {
  "$dotnet" run -c Release --project ports/unity/offline-bench/OfflineBench.csproj -- "$repo/data/balance" 6 "$tmp/upgrades.json" 4000
}
RUBEZH_PERF_AUDIT=1 RUBEZH_PERF_REALTIME="$pace" run >"$tmp/measured.csv" 2> >(tee "$tmp/perf.log" >&2)
RUBEZH_PERF_AUDIT=0 RUBEZH_PERF_REALTIME=0 run >"$tmp/reference.csv"
cmp "$tmp/reference.csv" "$tmp/measured.csv"
python3 - "$tmp/perf.log" "$tmp/measured.csv" "$mode" <<'PY'
import csv, sys
from pathlib import Path
lines = Path(sys.argv[1]).read_text().splitlines()
def values(line): return dict(entry.split("=", 1) for entry in line.split()[1:])
matches = [values(x) for x in lines if x.startswith("PERF_MATCH ")]
totals = [values(x) for x in lines if x.startswith("PERF_TOTAL ")]
assert len(matches) == 6 and len(totals) == 1, "missing measured matches"
total = totals[0]
rows = list(csv.DictReader(open(sys.argv[2])))
assert len(rows) == 6 and all(x["timeout"] == "0" for x in rows)
assert float(total["sim_minutes"]) >= 60.0, "missing 60 minutes of gameplay"
# Broad, deterministic allocation ceiling, not a latency or hardware FPS claim.
assert float(total["allocated_bytes_per_tick"]) <= 512, "managed allocation regression"
if sys.argv[3] == "paced":
    assert total["paced"] == "True" and float(total["wall_minutes"]) >= 60.0, "missing elapsed wall-time soak"
print("MAP001_PERF_OK", sys.argv[3], total)
PY
