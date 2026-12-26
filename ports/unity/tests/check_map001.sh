#!/usr/bin/env bash
# MAP-001 reproducible headless regression gate. Not Android/device/NET acceptance.
set -euo pipefail
repo=$(cd -- "$(dirname -- "$0")/../../.." && pwd)
cd "$repo"
dotnet=${DOTNET:-dotnet}
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
mode=${1:-regression}
case "$mode" in
  regression) count=12 ;;
  acceptance) count=108 ;;
  *) echo 'Usage: check_map001.sh [regression|acceptance]' >&2; exit 2 ;;
esac
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
python3 ports/unity/adapt_upgrades.py data/balance/upgrades.json "$tmp/upgrades.json"
"$dotnet" run --project ports/unity/three-lane-tests/ThreeLaneChecks.csproj -- "$repo/ports/unity/Art/Map/arena_three_lane.json"
"$dotnet" run --project ports/unity/map001-tests/Map001Checks.csproj -- "$repo/data/balance"
"$dotnet" run --project ports/unity/economy-tests/EconomyParity.csproj -- "$repo/data/balance" "$tmp/upgrades.json"
"$dotnet" run --project ports/unity/audio-tests/CombatAudioTests.csproj -- "$repo/data/balance"
"$dotnet" run --project ports/unity/hero-preview-tests/HeroPreviewChecks.csproj
"$dotnet" run --project ports/unity/objective-ui-tests/ObjectiveBrief.csproj
"$dotnet" build ports/unity/tests/MapParity.csproj
python3 -m unittest discover -s ports/unity/tests -p 'test_map*.py'
python3 -m unittest discover -s ports/unity/offline-bench -p 'test_audit_paired.py'
python3 ports/unity/prepare_content.py
python3 ports/unity/prepare_content.py --check
export RUBEZH_MAP_LAYOUT="$repo/ports/unity/Art/Map/arena_three_lane.json"
export RUBEZH_PAIRED_ROSTERS=1 RUBEZH_BOT_PILOT=opening
"$dotnet" run -c Release --project ports/unity/offline-bench/OfflineBench.csproj -- "$repo/data/balance" "$count" "$tmp/upgrades.json" 100 > "$tmp/matches.csv"
"$dotnet" run -c Release --project ports/unity/offline-bench/OfflineBench.csproj -- "$repo/data/balance" 12 "$tmp/upgrades.json" 100 > "$tmp/repeat.csv"
head -n 13 "$tmp/matches.csv" > "$tmp/first12.csv"
cmp "$tmp/first12.csv" "$tmp/repeat.csv"
python3 ports/unity/offline-bench/audit_paired.py "$tmp/matches.csv" > "$tmp/audit.json"
cat "$tmp/audit.json"
python3 - "$tmp/audit.json" "$mode" "$count" <<'PY'
import json, sys
from pathlib import Path
audit = json.loads(Path(sys.argv[1]).read_text())
assert audit["matches"] == int(sys.argv[3]), "incomplete match suite"
assert audit["pairs"] * 2 == audit["matches"], "incomplete mirror pairing"
if sys.argv[2] == "acceptance":
    assert audit["core_wins"] * 100 >= 95 * audit["matches"], "MAP-001 acceptance: <95% core finishes"
    assert 45*audit["core_wins"] <= 100*audit["blue_core_wins"] <= 55*audit["core_wins"], "MAP-001 acceptance: side bias"
else:
    # Regression smoke must complete a meaningful set; final acceptance is
    # intentionally separate and cannot go green with the present timeout gap.
    assert audit["core_wins"] >= 11, "MAP-001 smoke: excessive timeouts"
PY
# Real packet projection over complete authored-map matches, distinct seeds.
RUBEZH_AUTHORITY_QA=1 RUBEZH_PAIRED_ROSTERS=0 "$dotnet" run -c Release --project ports/unity/offline-bench/OfflineBench.csproj -- "$repo/data/balance" 2 "$tmp/upgrades.json" 4000 > "$tmp/net.csv"
cat "$tmp/net.csv"
test "$(grep -c '^NET_QA_FULL' "$tmp/net.csv")" = 2
bash ports/unity/tests/check_map001_perf.sh fast
echo "MAP001_HEADLESS_GATE_OK mode=$mode (private loopback and packet QA; no APK, device, visual or public network acceptance)"
