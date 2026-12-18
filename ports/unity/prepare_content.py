#!/usr/bin/env python3
"""Stage only original Arena inputs, without modifying or transcoding them."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import tempfile

PORT = Path(__file__).resolve().parent
REPO = PORT.parents[1]
OUT = PORT / "Assets" / "Rubezh" / "Imported"

def source_files(repo):
    balance = repo / "data/balance"
    roster = json.loads((balance / "heroes.json").read_text(encoding="utf-8"))["order"]
    if len(roster) != len(set(roster)) or any(not name.isascii() or not name.isalnum() for name in roster):
        raise ValueError("Malformed hero roster")
    translations = repo / "data/translations/texts.csv"
    with translations.open(encoding="utf-8-sig", newline="") as stream:
        table = csv.reader(stream)
        if next(table) != ["keys", "ru", "en", "id", "tl", "zh_CN"]:
            raise ValueError("Translations do not cover the expected five locales")
    inputs = list(balance.glob("*.json")) + [translations]
    for name in roster:
        model = repo / "assets/hero_models" / name
        inputs.extend((balance / f"hero_{name}.json", model / f"{name}.glb", model / "LICENSE.md"))
    creep_art = repo / "ports/unity/Art/Creeps"
    inputs.extend(creep_art / name for name in ("creep_blue.glb", "creep_red.glb", "PROVENANCE.md"))
    map_art = repo / "prototypes/ratibor_sandbox/assets/rubezh_v2"
    for name in ("terrain", "core_blue", "core_red", "tower_blue", "tower_red",
                 "healing_stone", "speed_stone", "guardian_sculpt"):
        inputs.append(map_art / (name + ".glb"))
    return sorted(set(inputs))

def expected(repo):
    files = {}
    manifest = []
    for path in source_files(repo):
        key = path.relative_to(repo).as_posix()
        data = path.read_bytes()
        files[key] = data
        manifest.append({"path": key, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()})
    files["manifest.json"] = (json.dumps({"files": manifest}, ensure_ascii=False, indent=2) + "\n").encode()
    return files

def stage(files, out, check):
    if check:
        missing = [key for key, data in files.items() if not (out / key).is_file()
                   or (out / key).read_bytes() != data]
        extras = [str(file.relative_to(out)) for file in out.rglob("*")
                  if file.is_file() and file.suffix != ".meta" and file.relative_to(out).as_posix() not in files]
        if missing or extras:
            raise ValueError(f"Staged content differs: missing/changed={missing}, extra={extras}")
        return
    for key, data in files.items():
        dest = out / key
        dest.parent.mkdir(parents=True, exist_ok=True)
        if dest.is_file() and dest.read_bytes() == data:
            continue
        with tempfile.NamedTemporaryFile(dir=dest.parent, delete=False) as tmp:
            tmp.write(data)
            pending = Path(tmp.name)
        pending.replace(dest)
    stage(files, out, True)

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="compare staged files with the source")
    args = parser.parse_args()
    files = expected(REPO)
    stage(files, OUT, args.check)
    print(f"PASS: {len(files) - 1} original inputs + SHA-256 manifest")

if __name__ == "__main__":
    main()
