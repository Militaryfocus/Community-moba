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
  regression|acceptance) ;;
  *) echo 'Usage: check_map001.sh [regression|acceptance]' >&2; exit 2 ;;
esac
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
python3 ports/unity/adapt_upgrades.py data/balance/upgrades.json "$tmp/upgrades.json"
"$dotnet" run --project ports/unity/three-lane-tests/ThreeLaneChecks.csproj -- "$repo/ports/unity/Art/Map/arena_three_lane.json"
"$dotnet" run --project ports/unity/map001-tests/Map001Checks.csproj -- "$repo/data/balance"
"$dotnet" run --project ports/unity/economy-tests/EconomyParity.csproj -- "$repo/data/balance" "$tmp/upgrades.json"
"$dotnet" run -c Release --project ports/unity/skill-lab -- "$repo/data/balance" --check
"$dotnet" run --project ports/unity/audio-tests/CombatAudioTests.csproj -- "$repo/data/balance"
"$dotnet" run --project ports/unity/hero-preview-tests/HeroPreviewChecks.csproj
"$dotnet" run -c Release --project ports/unity/gameplay-tests/GameplayChecks.csproj -- check
"$dotnet" run -c Release --no-build --project ports/unity/gameplay-tests/GameplayChecks.csproj -- river-check
"$dotnet" run -c Release --no-build --project ports/unity/gameplay-tests/GameplayChecks.csproj -- vision-check
"$dotnet" run -c Release --no-build --project ports/unity/gameplay-tests/GameplayChecks.csproj -- roles-check
python3 -B -m unittest discover -s ports/unity/gameplay-tests -p 'test_*.py'
"$dotnet" run -c Release --project ports/unity/team-tests/TeamChecks.csproj
"$dotnet" run -c Release --project ports/unity/merit-tests/MeritChecks.csproj -- --field-only
"$dotnet" run -c Release --project ports/unity/expedition-tests/ExpeditionChecks.csproj -- --edges
"$dotnet" run -c Release --no-build --project ports/unity/expedition-tests/ExpeditionChecks.csproj -- --guard
"$dotnet" run -c Release --project ports/unity/replay-tests/ReplayChecks.csproj
"$dotnet" run --project ports/unity/objective-ui-tests/ObjectiveBrief.csproj
"$dotnet" build ports/unity/tests/MapParity.csproj
python3 -m unittest discover -s ports/unity/tests -p 'test_map*.py'
python3 -m unittest discover -s ports/unity/offline-bench -p 'test_audit*.py'
python3 ports/unity/prepare_content.py
python3 ports/unity/prepare_content.py --check
# The short PR check covers both drafts. Acceptance runs all eight starts.
# The matrix sanitizes inherited experiment flags and builds OfflineBench once.
for name in ${!RUBEZH_@}; do unset "$name"; done
matrix=smoke
if [[ "$mode" == acceptance ]]; then matrix=acceptance; fi
python3 ports/unity/offline-bench/audit_balance.py "$matrix" "$tmp/matrix"
export RUBEZH_MAP_LAYOUT="$repo/ports/unity/Art/Map/arena_three_lane.json"
export RUBEZH_PAIRED_ROSTERS=1 RUBEZH_BOT_PILOT=opening
bench=ports/unity/offline-bench/bin/Release/net8.0/OfflineBench.dll
python3 ports/unity/offline-bench/check_selfplay.py
python3 ports/unity/offline-bench/check_tactics3.py
# Exercise the staged server entry point on Linux without privileges or timers.
# The production service additionally checks its real cgroup and mount namespace.
if [[ $(uname -s) == Linux && -x /usr/bin/ldd ]]; then
    stage="$tmp/arena-smoke"
    mkdir "$stage"
    ln -s "$repo/ports" "$stage/ports"
    ln -s "$repo/data" "$stage/data"
    cp ports/unity/offline-bench/systemd/{runner,test_runner}.py "$stage/"
    python3 -B "$stage/test_runner.py"
    (
        export DOTNET="$(command -v "$dotnet")"
        export DOTNET_PROCESSOR_COUNT=1 DOTNET_EnableDiagnostics=0 DOTNET_TieredCompilation=0
        cd "$stage"
        # Mirror systemd's 16M:infinity profile without changing the enclosing shell.
        /usr/bin/prlimit --core=0:0 --fsize=16777216:unlimited -- python3 -B - <<'PYTEST'
import os, subprocess, sys, tempfile
import runner as r
os.environ.pop('ARENA_CORECLR_FSIZE', None)
with tempfile.TemporaryDirectory() as d:
    out=r.P(d)
    subprocess.run([sys.executable,'-IB',r.sp.UNITY/'adapt_upgrades.py',r.sp.DATA/'upgrades.json',
                    out/'upgrades.json'],check=True)
    try:
        r.sp.preview(out,r.SEED)
    except ValueError as exc:
        if 'signal=SIGXFSZ' not in str(exc):
            raise
        print('CONTROL: 16 MiB reproduced SIGXFSZ',flush=True)
    else:
        print('CONTROL: this runtime accepts 16 MiB',flush=True)
os.environ['ARENA_CORECLR_FSIZE']='1'
r.check_file_limits()
r.smoke()
r.check_file_limits()
PYTEST
    )
fi
"$dotnet" "$bench" "$repo/data/balance" 12 "$tmp/upgrades.json" 100 > "$tmp/repeat.csv"
head -n 13 "$tmp/matrix/0-0-100.csv" > "$tmp/first12.csv"
cmp "$tmp/first12.csv" "$tmp/repeat.csv"
# Reverse the initiative for a separate pair, including a full tape round trip.
RUBEZH_INVERT_INITIATIVE=1 RUBEZH_REPLAY_AUDIT=1 RUBEZH_PICKER_DRAFT=1 \
  "$dotnet" "$bench" "$repo/data/balance" 2 "$tmp/upgrades.json" 100 > "$tmp/reverse.csv"
python3 ports/unity/offline-bench/audit_paired.py "$tmp/reverse.csv"
# Real packet projection over complete authored-map matches, distinct seeds.
RUBEZH_AUTHORITY_QA=1 RUBEZH_PAIRED_ROSTERS=0 "$dotnet" run -c Release --project ports/unity/offline-bench/OfflineBench.csproj -- "$repo/data/balance" 2 "$tmp/upgrades.json" 4000 > "$tmp/net.csv"
cat "$tmp/net.csv"
test "$(grep -c '^NET_QA_FULL' "$tmp/net.csv")" = 2
bash ports/unity/tests/check_map001_perf.sh fast
echo "MAP001_HEADLESS_GATE_OK mode=$mode (private loopback and packet QA; no APK, device, visual or public network acceptance)"
