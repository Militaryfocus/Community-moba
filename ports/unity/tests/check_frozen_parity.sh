#!/usr/bin/env bash
set -euo pipefail
here=$(cd -- "$(dirname -- "$0")" && pwd)
repo=$(cd -- "$here/../../.." && pwd)
oracle="$here/fixtures/godot48-map-oracle.json"
python3 - "$oracle" <<'PY'
import hashlib
import sys
from pathlib import Path
expected = "791a42e01a07e97882fa7311c1ba92d671f91a9000195f3224d90a9c343460b3"
actual = hashlib.sha256(Path(sys.argv[1]).read_bytes()).hexdigest()
if actual != expected:
    raise SystemExit(f"Frozen Godot baseline changed: {actual}")
PY
"${DOTNET:-dotnet}" run --project "$here/MapParity.csproj" -- \
    "$repo/data/balance/map.json" "$repo/data/balance/hero_iskra.json" "$oracle"
