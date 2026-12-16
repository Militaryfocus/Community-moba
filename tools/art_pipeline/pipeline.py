#!/usr/bin/env python3
"""Developer/artist CLI for the isolated Community-moba art pipeline."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from glb import TEXTURE_ROLES, inspect, require

# Godot 4.8 scene importers share meshes/generate_lods. OBJ also has
# a separate ResourceImporterOBJ (wavefront_obj) with a different option.
MODEL_SUFFIXES = {".glb", ".gltf", ".fbx", ".dae", ".blend", ".escn", ".obj"}

HERE = Path(__file__).resolve().parent


def read_object(path):
    value = json.loads(path.read_text(encoding="utf-8"))
    require(isinstance(value, dict), f"Expected JSON object: {path}")
    return value


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def role_contract(job):
    expectations = job.get("require_materials", {})
    require(isinstance(expectations, dict), "require_materials must map names to role arrays")
    roles = {}
    for name, entries in expectations.items():
        require(isinstance(name, str) and name and isinstance(entries, list)
                and all(isinstance(role, str) and role in TEXTURE_ROLES for role in entries),
                "Each require_materials entry needs valid roles: albedo, normal, orm")
        roles[name] = set(entries)

    baked = job.get("baked_materials", {})
    require(isinstance(baked, dict), "baked_materials must map names to PNG path maps")
    files = []
    for name, entries in baked.items():
        require(isinstance(name, str) and name and isinstance(entries, dict)
                and "albedo" in entries and set(entries) <= TEXTURE_ROLES
                and all(isinstance(path, str) and path and Path(path).suffix.casefold() == ".png"
                        for path in entries.values()), "Each baked material must specify albedo PNG and optional normal/ORM PNG")
        files.extend(entries.values())
        roles.setdefault(name, set()).update(entries)
    return {name: sorted(values) for name, values in sorted(roles.items())}, files


def provenance(job):
    proof = job.get("provenance")
    fields = ("author", "license", "source")
    require(isinstance(proof, dict) and all(isinstance(proof.get(key), str) and proof[key].strip()
                                           for key in fields), "provenance needs author, license and source")
    sources = proof.get("third_party", [])
    require(isinstance(sources, list) and all(isinstance(item, dict)
            and all(isinstance(item.get(k), str) and item[k].strip() for k in (*fields, "asset"))
            for item in sources), "third_party needs asset, author, license and source per entry")
    return proof


def write_report(path, report):
    path.write_text(json.dumps(report, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def prepare_job(job_path, out, replace):
    job_path = job_path.resolve(strict=True)
    job = read_object(job_path)
    require(job.get("schema") == 1, "Job schema must be 1")
    asset = job.get("asset")
    require(isinstance(asset, str) and re.fullmatch(r"[a-z0-9][a-z0-9_-]*", asset), "Invalid asset slug")
    origin = provenance(job)
    expected, images = role_contract(job)
    source = job.get("source_blend")
    preview = job.get("preview_card", False)
    require(isinstance(preview, bool), "preview_card must be a boolean")
    if preview:
        require(source is None and len(job.get("baked_materials", {})) == 1,
                "PNG-only preview needs exactly one baked material and no source_blend")
    else:
        require(isinstance(source, str) and Path(source).suffix.casefold() == ".blend",
                "Expected source_blend .blend path (or preview_card: true)")
    inputs = images if preview else [source, *images]
    paths = {name: (job_path.parent / name).resolve(strict=True) for name in sorted(set(inputs))}
    require(all(path.is_file() for path in paths.values()), "Source paths must be regular files")
    out = out.resolve()
    target, sidecar = out / f"{asset}.glb", out / f"{asset}.art.json"
    require(replace or not any(p.exists() or p.is_symlink() for p in (target, sidecar)), f"Output exists: {asset}; use --replace")
    require(not any(p.is_dir() for p in (target, sidecar)), f"Output is a directory: {asset}")
    return job_path, target, sidecar, source, paths, preview, expected, origin


def run_job(prepared, blender):
    job_path, target, sidecar, source, paths, preview, expected, origin = prepared
    blender = str(Path(blender).resolve()) if Path(blender).is_file() else blender
    asset, out = target.stem, target.parent
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=f".{asset}-", dir=out) as work:
        staging = Path(work)
        staged_glb = staging / target.name
        command = [blender, "--background", "--factory-startup", "--disable-autoexec", "--threads", "1"]
        if not preview:
            command.append(str(paths[source]))
        command.extend(["--python-exit-code", "1", "--python", str(HERE / "blender_export.py"),
                        "--", "--job", str(job_path), "--output", str(staged_glb)])
        result = subprocess.run(command, cwd=staging, text=True, capture_output=True, check=False, timeout=600)
        if result.returncode:
            raise RuntimeError(f"Blender failed ({result.returncode}):\n{result.stdout}\n{result.stderr}")
        version = next((line.removeprefix("ART_EXPORT ") for line in result.stdout.splitlines()
                        if line.startswith("ART_EXPORT ")), None)
        require(version is not None, "Did not receive the Blender export marker")
        metrics = inspect(staged_glb, expected)
        report = {"schema": 1, "asset": asset, "provenance": origin, "blender": version,
                  "input_sha256": {name: digest(path) for name, path in paths.items()},
                  "glb": metrics, "required_materials": expected, "preview_card": preview,
                  "settings": {"generate_lods": False, "decimation": False, "mesh_compression": False}}
        staged_sidecar = staging / sidecar.name
        write_report(staged_sidecar, report)
        staged_glb.replace(target)
        staged_sidecar.replace(sidecar)
    print(f"{target}: {metrics['triangles']} triangles, {metrics['images']} images, sha256 {metrics['sha256']}")
    return target


def export_job(job_path, out, blender, replace):
    return run_job(prepare_job(job_path, out, replace), blender)


def check_import_presets(paths):
    for path in paths:
        model = Path(path.stem)
        require(path.suffix.casefold() == ".import" and model.suffix.casefold() in MODEL_SUFFIXES,
                f"Expected a Godot 3D model .import preset: {path}")
        section = ""
        options = {}
        for line in path.read_text(encoding="utf-8").splitlines():
            line = line.strip()
            if re.fullmatch(r"\[[A-Za-z0-9_]+\]", line):
                section = line[1:-1]
            key, sep, value = line.partition("=")
            if sep:
                options.setdefault((section, key.strip()), []).append(value.strip())
        lod_key = "meshes/generate_lods"
        if model.suffix.casefold() == ".obj":
            importer = options.get(("remap", "importer"))
            require(importer in (['"wavefront_obj"'], ['"scene"']),
                    f'{path}: expected OBJ importer "wavefront_obj" or "scene" in [remap]')
            if importer == ['"wavefront_obj"']:
                lod_key = "generate_lods"
        require(options.get(("params", lod_key)) == ["false"],
                f"{path}: expected exactly one {lod_key}=false in [params]")
        # Per-mesh overrides in _subresources ("generate/lods": 0 inherit, 1 enable,
        # 2 disable) can turn LODs back on for single meshes. Only inherit/disable pass.
        text = path.read_text(encoding="utf-8")
        for match in re.finditer(r'"generate/lods"\s*:\s*([^,}\s]+)', text):
            require(match.group(1) in ("0", "2"),
                    f"{path}: per-mesh _subresources generate/lods={match.group(1)} enables LODs")
        require(not re.search(r'"(?:lods/|generate_lods)', text),
                f"{path}: per-mesh LOD settings in _subresources are not allowed")


def check_changed_imports(base):
    def git(*args):
        return subprocess.check_output(["git", *args])

    root = Path(os.fsdecode(git("rev-parse", "--show-toplevel")).rstrip("\n"))
    result = subprocess.run(["git", "merge-base", "--", base, "HEAD"],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, check=False)
    require(result.returncode == 0 and result.stdout,
            f"No Git merge base between {base!r} and HEAD. Check --base and fetch full history "
            "(CI: fetch-depth: 0; shallow checkout: git fetch --unshallow).")
    merge_base = result.stdout.decode("ascii").strip()
    changed = git("diff", "--no-ext-diff", "--no-renames", "--name-only", "-z",
                  merge_base, "HEAD", "--").split(b"\0")
    assets = set()
    for entry in changed:
        if not entry:
            continue
        path = root / os.fsdecode(entry)
        lower = path.name.casefold()
        if path.suffix.casefold() in MODEL_SUFFIXES:
            assets.add(path)
        elif path.suffix.casefold() == ".import" and Path(path.stem).suffix.casefold() in MODEL_SUFFIXES:
            assets.add(path.with_name(path.name[:-len(".import")]))
        elif lower == ".gdignore" and not path.is_file():
            # Removing (or replacing with a non-file) .gdignore can make previously invisible assets importable.
            assets.update(p for p in path.parent.rglob("*") if p.suffix.casefold() in MODEL_SUFFIXES)
    presets = []
    for asset in sorted(assets):
        if not asset.exists() and not asset.is_symlink():
            continue  # Removing a model (and its import preset) is allowed.
        if any((parent / ".gdignore").is_file() for parent in asset.parents
               if parent == root or root in parent.parents):
            continue
        require(asset.is_file() and not asset.is_symlink(), f"Not a regular 3D model: {asset}")
        preset = asset.with_name(asset.name + ".import")
        require(preset.is_file() and not preset.is_symlink(), f"Missing regular import preset: {preset}")
        presets.append(preset)
    check_import_presets(presets)
    return len(presets)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="action", required=True)
    for action in ("export", "batch"):
        cmd = sub.add_parser(action)
        cmd.add_argument("input", type=Path)
        cmd.add_argument("--out", type=Path, required=True)
        cmd.add_argument("--blender", default="blender")
        cmd.add_argument("--replace", action="store_true")
    validate = sub.add_parser("validate")
    validate.add_argument("glb", type=Path)
    validate.add_argument("--job", type=Path)
    smoke = sub.add_parser("godot-smoke")
    smoke.add_argument("glb", type=Path)
    smoke.add_argument("--godot", default="godot")
    lod = sub.add_parser("check-import-presets")
    lod.add_argument("paths", type=Path, nargs="+")
    changed = sub.add_parser("check-changed-imports")
    changed.add_argument("--base", required=True, help="Base Git revision; compares merge-base to HEAD")
    args = parser.parse_args()
    if args.action == "validate":
        expected = role_contract(read_object(args.job))[0] if args.job else None
        print(json.dumps(inspect(args.glb, expected), ensure_ascii=False, indent=2, sort_keys=True))
    elif args.action == "godot-smoke":
        from godot_smoke import run
        print(json.dumps(run(args.glb, args.godot), ensure_ascii=False, indent=2, sort_keys=True))
    elif args.action == "check-changed-imports":
        print(f"Changed LOD import presets: {check_changed_imports(args.base)} checked")
    elif args.action == "check-import-presets":
        check_import_presets(args.paths)
        print(f"LOD import presets: {len(args.paths)} checked")
    elif args.action == "export":
        export_job(args.input, args.out, args.blender, args.replace)
    else:
        batch = read_object(args.input)
        paths = batch.get("jobs")
        require(batch.get("schema") == 1 and isinstance(paths, list) and paths
                and all(isinstance(p, str) and p for p in paths), "Expected schema 1 with nonempty jobs array")
        jobs = [(args.input.parent / path).resolve(strict=True) for path in paths]
        prepared = [prepare_job(path, args.out, args.replace) for path in jobs]
        targets = {entry[1] for entry in prepared}
        require(len(targets) == len(prepared), "Batch contains duplicate asset slugs")
        for entry in prepared:
            run_job(entry, args.blender)



if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, TypeError, KeyError, RuntimeError, subprocess.SubprocessError) as error:
        print(f"art-pipeline: {error}", file=sys.stderr)
        raise SystemExit(1) from error
