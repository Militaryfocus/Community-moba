#!/usr/bin/env bash
set -euo pipefail
here=$(cd -- "$(dirname -- "$0")" && pwd)
repo=$(cd -- "$here/../../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
export XDG_DATA_HOME="$tmp/data" XDG_CONFIG_HOME="$tmp/config" XDG_CACHE_HOME="$tmp/cache"
mkdir -p "$XDG_DATA_HOME" "$XDG_CONFIG_HOME" "$XDG_CACHE_HOME" "$tmp/godot"
# Godot's importer updates sidecars. Keep the source working copy and its .import files untouched.
tar -C "$repo" --exclude='./.git' --exclude='./.godot' --exclude='./ports' -cf - . |
    tar -C "$tmp/godot" -xf -
"${GODOT:-godot}" --headless --path "$tmp/godot" --import >"$tmp/import.log" 2>&1 || { cat "$tmp/import.log" >&2; exit 1; }
"${GODOT:-godot}" --headless --path "$tmp/godot" --script "$here/map_oracle.gd" >"$tmp/oracle.log" 2>&1 || { cat "$tmp/oracle.log" >&2; exit 1; }
grep -q -E '^SCRIPT ERROR:|^ERROR:' "$tmp/oracle.log" && { cat "$tmp/oracle.log" >&2; exit 1; }
sed -n 's/^MAP_ORACLE //p' "$tmp/oracle.log" >"$tmp/oracle.json"
test -s "$tmp/oracle.json"
"${DOTNET:-dotnet}" run --project "$here/MapParity.csproj" -- \
    "$repo/data/balance/map.json" "$repo/data/balance/hero_iskra.json" "$tmp/oracle.json"
