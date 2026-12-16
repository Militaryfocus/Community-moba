#!/usr/bin/env python3
"""Positive and negative integration checks for the original PBR fixture."""
import argparse
import json
from pathlib import Path
import struct
import subprocess
import tempfile

from glb import inspect, read, require
from godot_smoke import run
from pipeline import HERE, digest, export_job


def write_mutation(path, doc, binary):
    body = json.dumps(doc, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    body += b" " * (-len(body) % 4)
    path.write_bytes(struct.pack("<4sII", b"glTF", 2, 28 + len(body) + len(binary))
                     + struct.pack("<I4s", len(body), b"JSON") + body
                     + struct.pack("<I4s", len(binary), b"BIN\0") + binary)


def rejected(path, match, **kwargs):
    try:
        inspect(path, **kwargs)
    except ValueError as error:
        require(match in str(error), f"Incorrect validation: {error}")
    else:
        raise AssertionError(f"Bad GLB accepted: {path.name}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--blender", default="blender")
    parser.add_argument("--godot", default="godot")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="arena-fixture-") as directory:
        root = Path(directory)
        subprocess.run([args.blender, "--background", "--factory-startup", "--threads", "1",
                        "--python-exit-code", "1", "--python", str(HERE / "make_fixture.py"),
                        "--", "--out", str(root / "source")], check=True, timeout=180)
        job = root / "source/job.json"
        source = root / "source/fixture.blend"
        before = digest(source)
        first = export_job(job, root / "one", args.blender, False)
        second = export_job(job, root / "two", args.blender, False)
        roles = {"FixturePBR": ["albedo", "normal", "orm"]}
        report = inspect(first, roles)
        require(report["triangles"] == 2 and report["images"] == 3, f"Unexpected fixture metrics: {report}")
        require(digest(source) == before, "Export changed the .blend input")
        require(digest(first) == digest(second), "Repeated export of the same fixture differed")
        preview_input = json.loads(job.read_text(encoding="utf-8"))
        preview_input.pop("source_blend")
        preview_input.update(asset="png-preview", preview_card=True)
        preview_job = job.parent / "preview.json"
        preview_job.write_text(json.dumps(preview_input), encoding="utf-8")
        preview = export_job(preview_job, root / "preview", args.blender, False)
        require(inspect(preview, roles)["triangles"] == 2, "PNG-only preview is not a two-triangle card")
        doc, binary, _, _ = read(first)
        doc["images"][0]["uri"] = "elsewhere.png"
        bad = root / "bad.glb"
        write_mutation(bad, doc, binary)
        rejected(bad, "External/data-URI images")
        del doc["images"][0]["uri"]
        doc["extensionsUsed"] = [*doc.get("extensionsUsed", []), "MSFT_lod"]
        write_mutation(bad, doc, binary)
        rejected(bad, "Unsupported pipeline extensions")
        rejected(first, "material not used", required={"Nonexistent": ["normal"]})
        partial = root / "truncated.glb"
        partial.write_bytes(first.read_bytes()[:-1])
        rejected(partial, "header/length")
        scene = run(first, args.godot)
        require(scene["instance_triangles"] == 2 and scene["mesh_nodes"] == 1
                and not scene["generate_lods"], f"Unexpected Godot geometry: {scene}")
        print(json.dumps({"glb": report, "godot": scene, "repeat_sha256_match": True,
                          "input_unchanged": True, "png_preview": True, "negative_cases": 4}, sort_keys=True))
        print("ART PIPELINE FIXTURE PASS")


if __name__ == "__main__":
    main()
