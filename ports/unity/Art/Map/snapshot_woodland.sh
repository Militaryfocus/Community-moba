#!/usr/bin/env bash
set -euo pipefail
here=$(cd -- "$(dirname -- "$0")" && pwd)
repo=$(cd -- "$here/../../../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
mkdir -p "$tmp/godot"
tar -C "$repo/prototypes/ratibor_sandbox" --exclude='./.godot' -cf - . | tar -C "$tmp/godot" -xf -
cp "$repo/data/balance/map.json" "$tmp/godot/canonical_map.json"
cp "$repo/scripts/shared/arena_side_paths.gd" "$tmp/godot/"
cp "$here/export_woodland.gd" "$tmp/godot/"
export XDG_DATA_HOME="$tmp/data" XDG_CONFIG_HOME="$tmp/config" XDG_CACHE_HOME="$tmp/cache"
mkdir -p "$XDG_DATA_HOME" "$XDG_CONFIG_HOME" "$XDG_CACHE_HOME"
"${GODOT:-godot}" --headless --path "$tmp/godot" --import >"$tmp/import.log" 2>&1 || { cat "$tmp/import.log" >&2; exit 1; }
"${GODOT:-godot}" --headless --path "$tmp/godot" -s export_woodland.gd -- "$tmp/woodland.json" >"$tmp/export.log" 2>&1 || { cat "$tmp/export.log" >&2; exit 1; }
if grep -qE '^(SCRIPT ERROR|ERROR):' "$tmp/export.log"; then cat "$tmp/export.log" >&2; exit 1; fi
python3 - "$repo" "$tmp/woodland.json" "$here/woodland.json" "${1:-}" <<'PY'
import hashlib, json, pathlib, sys
repo, source, output = map(pathlib.Path, sys.argv[1:4])
cfg = json.loads(source.read_text())
paths = ["data/balance/map.json", "scripts/shared/arena_side_paths.gd"]
paths += ["prototypes/ratibor_sandbox/scripts/view/" + p for p in
          ("rubezh_layout.gd", "forest_trails.gd", "rubezh_forest/forest.gd")]
paths.append("ports/unity/Art/Map/export_woodland.gd")
cfg["sources"] = {p: hashlib.sha256((repo/p).read_bytes()).hexdigest() for p in paths}
round_row = lambda row: [round(v, 6) for v in row]
batches = []
for batch in cfg.pop("batches"):
    values = [v for row in batch["rows"] for v in round_row(row)]
    batches.append({"asset": batch["asset"], "matrices": values})
cfg["batches"] = batches
cfg["trailVertices"] = [v for row in cfg["trailVertices"] for v in round_row(row)]
data = json.dumps(cfg, separators=(",", ":"), ensure_ascii=False) + "\n"
if sys.argv[4] == '--check':
    if output.read_text() != data:
        raise SystemExit("Unity woodland snapshot is stale")
else:
    output.write_text(data)
print(f"PASS: {cfg['treeCount']} trees, {cfg['brushCount']} brush volumes, {cfg['trailCount']} trail paths, {len(cfg['trailVertices']) // 24} dirt triangles")
PY
