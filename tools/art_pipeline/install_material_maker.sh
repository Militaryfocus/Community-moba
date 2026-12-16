#!/usr/bin/env bash
# Portable Linux x86_64 install; no sudo, PATH changes or setup of desktop drivers.
set -euo pipefail

version=1.8
archive_sha=8e8eb7050e75086cfafeb4ddc0b09c4fe117f529693e611d6fccca1651e913b3
archive_url=https://github.com/RodZill4/material-maker/releases/download/1.8/material_maker_1_8_linux.tar.gz
root="${1:-$HOME/.local/opt/arena-art}"
target="$root/material-maker-$version"
binary="$target/material_maker.x86_64"

if [ "$(uname -s)" != Linux ] || [ "$(uname -m)" != x86_64 ]; then
  printf '%s\n' 'Use the official Material Maker release for your platform.' >&2
  exit 1
fi
if [ -x "$binary" ] && [ -f "$target/.archive-sha256" ] &&
  grep -qx "$archive_sha" "$target/.archive-sha256"; then
  printf '%s\n' "$binary"
  exit 0
fi
if [ -e "$target" ]; then
  printf '%s\n' "Refusing to overwrite an existing installation: $target" >&2
  exit 1
fi

mkdir -p "$root"
stage="$(mktemp -d "$root/.materialmaker.XXXXXX")"
trap 'rm -rf -- "$stage"' EXIT
curl --proto '=https' --tlsv1.2 --fail --silent --show-error --location --retry 2 \
  --max-time 180 --output "$stage/release.tar.gz" "$archive_url"
printf '%s  %s\n' "$archive_sha" "$stage/release.tar.gz" | sha256sum --check --status
python3 - "$stage/release.tar.gz" "$stage" <<'PY'
import sys
import tarfile

with tarfile.open(sys.argv[1]) as archive:
    archive.extractall(sys.argv[2], filter="data")
PY
src="$stage/material_maker_1_8_linux"
test -x "$src/material_maker.x86_64"
printf '%s\n' "$archive_sha" >"$src/.archive-sha256"
# Atomic rename within the install directory; never replace a concurrent install.
mv -n -T -- "$src" "$target"
test -x "$binary"
grep -qx "$archive_sha" "$target/.archive-sha256"
printf '%s\n' "$binary"
