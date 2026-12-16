"""Validate the GLB and exercise Godot 4.8 Compatibility in a disposable project."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from glb import inspect, require

HERE = Path(__file__).resolve().parent


def run(glb: Path, godot: str):
    godot = str(Path(godot).resolve()) if Path(godot).is_file() else godot
    version = subprocess.run([godot, "--version"], text=True, capture_output=True, check=True).stdout.strip()
    require(version.startswith("4.8."), f"Smoke test requires Godot 4.8, found {version}")
    model = inspect(glb)
    with tempfile.TemporaryDirectory(prefix="arena-art-smoke-") as directory:
        root = Path(directory)
        shutil.copyfile(glb, root / "asset.glb")
        shutil.copyfile(HERE / "smoke.gd", root / "smoke.gd")
        (root / "project.godot").write_text(
            'config_version=5\n[application]\nconfig/name="Arena art smoke"\n'
            '[rendering]\nrenderer/rendering_method="gl_compatibility"\n'
            'renderer/rendering_method.mobile="gl_compatibility"\n', encoding="utf-8")
        uid = hashlib.md5(b"res://asset.glb", usedforsecurity=False).hexdigest()
        dest = f"res://.godot/imported/asset.glb-{uid}.scn"
        # Configure before the first import: generated LODs are never requested.
        (root / "asset.glb.import").write_text(
            '[remap]\nimporter="scene"\nimporter_version=1\ntype="PackedScene"\n'
            f'path="{dest}"\n[deps]\nsource_file="res://asset.glb"\ndest_files=["{dest}"]\n'
            '[params]\nmeshes/generate_lods=false\n'
            'meshes/ensure_tangents=true\n', encoding="utf-8")
        env = os.environ.copy()
        for key in ("DATA", "CONFIG", "CACHE"):
            directory = root / ("xdg-" + key.lower())
            directory.mkdir()
            env[f"XDG_{key}_HOME"] = str(directory)
        # 4.8 editor initializes this profiler folder on headless import too.
        (Path(env["XDG_DATA_HOME"]) / "godot/app_userdata/Arena art smoke/objectdb_snapshots").mkdir(parents=True)
        for flags in (["--import"], ["--script", "res://smoke.gd"]):
            result = subprocess.run([godot, "--headless", "--path", str(root), *flags], cwd=root, env=env,
                                    text=True, capture_output=True, check=False, timeout=180)
            output = result.stdout + "\n" + result.stderr
            if result.returncode or any(line.startswith(("ERROR:", "SCRIPT ERROR:")) for line in output.splitlines()):
                raise RuntimeError(f"Godot failed ({' '.join(flags)}):\n{output}")
        require("meshes/generate_lods=false" in (root / "asset.glb.import").read_text(encoding="utf-8"),
                "Godot did not preserve the no-LOD setting")
        line = next((line for line in output.splitlines() if line.startswith("ART_GODOT ")), None)
        require(line is not None, "No Godot smoke result")
        return {"godot": version, "glb_sha256": model["sha256"],
                "generate_lods": False, **json.loads(line.removeprefix("ART_GODOT "))}
