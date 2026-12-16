#!/usr/bin/env python3
"""Positive and negative integration checks for the original PBR fixture."""
import argparse
from copy import deepcopy
import sys
import json
from pathlib import Path
import struct
import subprocess
import tempfile

from glb import inspect, read, require
from godot_smoke import run
from pipeline import HERE, check_import_presets, digest, export_job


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
        pristine, binary, _, _ = read(first)
        prim = pristine["meshes"][0]["primitives"][0]
        positions, indices = prim["attributes"]["POSITION"], prim["indices"]
        for index, key, value, reason in [
            (positions, "count", 3_000_000, "Positions accessor span"),
            (indices, "count", 3_000_000, "Indices accessor span"),
            (positions, "byteOffset", 36, "Positions accessor span"),
            (indices, "byteOffset", 1, "indices accessor stride/alignment"),
        ]:
            mutated = deepcopy(pristine)
            mutated["accessors"][index][key] = value
            write_mutation(bad, mutated, binary)
            rejected(bad, reason)
        mutated = deepcopy(pristine)
        pos_view = mutated["accessors"][positions]["bufferView"]
        mutated["bufferViews"][pos_view]["byteStride"] = 16
        write_mutation(bad, mutated, binary)
        rejected(bad, "Positions accessor span")
        mutated = deepcopy(pristine)
        mutated["materials"][0].pop("name", None)
        write_mutation(bad, mutated, binary)
        rejected(bad, "Material needs a nonempty name")
        mutated = deepcopy(pristine)
        del mutated["textures"][0]["source"]
        write_mutation(bad, mutated, binary)
        rejected(bad, "Invalid embedded image index")

        preset = root / "valid.glb.import"
        preset.write_text("[params]\nmeshes/generate_lods=false\n_subresources={\n}\n", encoding="utf-8")
        check_import_presets([preset])
        preset.write_text("[params]\nmeshes/generate_lods=true\n", encoding="utf-8")
        try:
            check_import_presets([preset])
        except ValueError as error:
            require("meshes/generate_lods=false" in str(error), "Incorrect preset error")
        else:
            raise AssertionError("LOD-enabled preset accepted")

        invalid_job = job.parent / "invalid.json"
        broken = json.loads(job.read_text(encoding="utf-8"))
        broken.update(asset="invalid", provenance={})
        invalid_job.write_text(json.dumps(broken), encoding="utf-8")
        batch = job.parent / "batch.json"
        batch.write_text(json.dumps({"schema": 1, "jobs": [job.name, invalid_job.name]}), encoding="utf-8")
        batch_out = root / "batch"
        cmd = [sys.executable, str(HERE / "pipeline.py"), "batch", str(batch), "--out", str(batch_out),
               "--blender", args.blender]
        result = subprocess.run(cmd, capture_output=True, text=True, timeout=180)
        require(result.returncode == 1 and "provenance" in result.stderr and not batch_out.exists(),
                f"Invalid second job was not rejected before export: {result}")
        broken.update(provenance=json.loads(job.read_text(encoding="utf-8"))["provenance"],
                      source_blend="unapplied.blend")
        invalid_job.write_text(json.dumps(broken), encoding="utf-8")
        try:
            export_job(invalid_job, root / "unapplied", args.blender, False)
        except RuntimeError as error:
            require("Unapplied modifier" in str(error), f"Incorrect modifier error: {error}")
        else:
            raise AssertionError("Unapplied modifier silently exported")
        scene = run(first, args.godot)
        require(scene["instance_triangles"] == 2 and scene["mesh_nodes"] == 1
                and not scene["generate_lods"], f"Unexpected Godot geometry: {scene}")
        print(json.dumps({"glb": report, "godot": scene, "repeat_sha256_match": True,
                          "input_unchanged": True, "png_preview": True, "negative_cases": 14}, sort_keys=True))
        print("ART PIPELINE FIXTURE PASS")


if __name__ == "__main__":
    main()
