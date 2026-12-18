#!/usr/bin/env python3
"""Stage tracked resources for a Godot-to-Unity port and inventory manual work."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path, PurePosixPath
import subprocess

from prepare_content import PORT, REPO, source_files, stage

OUT = PORT / "MigrationStaging"
PROTOTYPE = "prototypes/ratibor_sandbox/"
ASSET_ROOTS = ("assets/", PROTOTYPE + "assets/")
PORTABLE = {
    ".glb": "model", ".gltf": "model", ".bin": "model_buffer",
    ".png": "texture", ".jpg": "texture", ".jpeg": "texture", ".webp": "texture_review",
    ".tga": "texture", ".exr": "texture", ".svg": "texture_review",
    ".wav": "audio", ".ogg": "audio", ".mp3": "audio", ".flac": "audio_review",
}
MANUAL_TYPES = {
    ".gd": "gameplay_or_tools", ".gdshader": "shader", ".tscn": "scene",
    ".res": "godot_resource", ".tres": "godot_resource", ".b85": "packed_source",
}

def json_bytes(data):
    return (json.dumps(data, ensure_ascii=False, indent=2, sort_keys=True) + "\n").encode("utf-8")

def tracked_paths(repo):
    raw = subprocess.check_output(["git", "-C", str(repo), "ls-files", "-z"])
    return sorted(set(p.decode("utf-8") for p in raw.split(b"\0") if p))

def assets_plan(repo):
    tracked = tracked_paths(repo)
    selected = {p.relative_to(repo).as_posix(): "arena_input" for p in source_files(repo)}
    manual = {}
    for key in tracked:
        file = PurePosixPath(key)
        suffix = file.suffix.lower()
        prefix_match = any(key.startswith(root) for root in ASSET_ROOTS)
        if prefix_match and suffix in PORTABLE:
            selected[key] = PORTABLE[suffix]
        elif prefix_match and suffix == ".json":
            selected[key] = "data"
        elif prefix_match and file.name.lower().startswith(("license", "wispmere", "readme")) and suffix in {".md", ".txt"}:
            selected[key] = "provenance"
        elif key.startswith(PROTOTYPE + "MAP_") and suffix == ".md":
            selected[key] = "provenance"
        elif suffix in MANUAL_TYPES and not key.startswith("ports/"):
            manual[key] = MANUAL_TYPES[suffix]
    selected["LICENSE"] = "provenance"
    selected["docs/COMBAT_AUDIO.md"] = "provenance"
    return dict(sorted(selected.items())), dict(sorted(manual.items()))

def expected(repo):
    selected, manual = assets_plan(repo)
    files, rows, classifications = {}, [], Counter()
    seen = set()
    for key, group in selected.items():
        relative = PurePosixPath(key)
        source = repo / key
        if relative.is_absolute() or ".." in relative.parts or key.casefold() in seen:
            raise ValueError(f"Unsafe or case-colliding path: {key}")
        if source.resolve() != source.absolute() or not source.is_file():
            raise ValueError(f"Missing file or symlink: {key}")
        seen.add(key.casefold())
        data = source.read_bytes()
        files[key] = data
        classifications[group] += 1
        rows.append({"path": key, "group": group, "bytes": len(data),
                     "sha256": hashlib.sha256(data).hexdigest()})
    files["migration_report.json"] = json_bytes({
        "schema": 1,
        "staged_counts": dict(classifications),
        "staged": rows,
        "requires_port": [{"path": k, "group": v} for k, v in manual.items()],
        "notes": [
            "Staging preserves original bytes; it does not edit or load the Unity project.",
            "Import settings, shaders, scene links and audio that Godot generates in code still need porting.",
            "Review provenance before including a staged asset in an APK.",
            "Compare gameplay behavior using tests/check_parity.sh; GDScript is not translated.",
        ],
    })
    return files, classifications, Counter(manual.values())

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="verify the staged copy without writing")
    args = parser.parse_args()
    files, staged, manual = expected(REPO)
    if OUT.resolve() != OUT.absolute() or any(p.is_symlink() for p in OUT.rglob("*")):
        raise SystemExit("Refusing to stage through symlinks.")
    stage(files, OUT, args.check)
    print(f"PASS: {len(files) - 1} inputs verified; {sum(manual.values())} Godot files require porting.")
    print("Staged:", dict(sorted(staged.items())))
    print("Requires port:", dict(sorted(manual.items())))
    print(OUT / "migration_report.json")

if __name__ == "__main__":
    main()
