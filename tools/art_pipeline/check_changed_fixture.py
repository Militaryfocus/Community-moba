#!/usr/bin/env python3
"""Exercise the pull-request import gate in an isolated Git repository."""
from pathlib import Path
import subprocess
import sys
import tempfile

from pipeline import HERE, require


def main():
    with tempfile.TemporaryDirectory(prefix="arena-lod-gate-") as directory:
        root = Path(directory)

        def git(*args):
            return subprocess.check_output(["git", "-C", directory, *args], text=True).strip()

        def put(path, text):
            file = root / path
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_text(text, encoding="utf-8")

        def commit():
            git("add", "-A")
            git("-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                "commit", "-qm", "test fixture")
            return git("rev-parse", "HEAD")

        def run(base, expected, message):
            result = subprocess.run([sys.executable, str(HERE / "pipeline.py"),
                                     "check-changed-imports", "--base", base],
                                    cwd=root, capture_output=True, text=True, timeout=15)
            require(result.returncode == expected and message in result.stdout + result.stderr,
                    f"Unexpected gate result: {result}")

        enabled = "[params]\nmeshes/generate_lods=true\n"
        disabled = enabled.replace("true", "false")
        git("init", "-q")
        put("legacy.glb", "legacy")
        put("legacy.glb.import", enabled)
        put("source/.gdignore", "")
        put("source/no preset.glb", "not scanned")
        base = commit()
        put("README", "unrelated edit")
        commit()
        run(base, 0, "0 checked")

        put("new art/temple.glb", "new geometry")
        commit()
        run(base, 1, "Missing regular import preset")
        put("new art/temple.glb.import", enabled)
        commit()
        run(base, 1, "meshes/generate_lods=false")
        put("new art/temple.glb.import", disabled)
        put("source/ignored.GLb", "not scanned")
        good = commit()
        run(base, 0, "1 checked")

        put("legacy.glb", "changed geometry")
        commit()
        run(good, 1, "legacy.glb.import")
        git("reset", "--hard", good)
        put("legacy.glb.import", enabled + "another_option=true\n")
        commit()
        run(good, 1, "legacy.glb.import")
        git("reset", "--hard", good)
        (root / "new art/temple.glb.import").unlink()
        commit()
        run(good, 1, "Missing regular import preset")
        (root / "new art/temple.glb").unlink()
        commit()
        run(good, 0, "0 checked")
        (root / "source/.gdignore").unlink()
        commit()
        run(good, 1, "Missing regular import preset")
        git("reset", "--hard", good)
        put("scene.gltf", "new scene")
        commit()
        run(good, 1, "Missing regular import preset")
        put("scene.gltf.import", disabled)
        put("mesh.obj", "new mesh")
        put("mesh.obj.import", '[remap]\nimporter="wavefront_obj"\n[params]\ngenerate_lods=false\n')
        put("scene.obj", "new scene")
        put("scene.obj.import", '[remap]\nimporter="scene"\n' + disabled)
        mixed = commit()
        run(good, 0, "3 checked")
        put("mesh.obj.import", '[remap]\nimporter="wavefront_obj"\n[params]\ngenerate_lods=true\n'
                               "meshes/generate_lods=false\n")
        commit()
        run(mixed, 1, "exactly one generate_lods=false")
        git("reset", "--hard", mixed)
        put("scene.gltf.import", disabled + '_subresources={"meshes": {"Tower": {"generate/lods": 1}}}\n')
        commit()
        run(mixed, 1, "generate/lods=1 enables LODs")
        git("reset", "--hard", mixed)
        put("scene.gltf.import", disabled + '_subresources={\n"meshes": {\n"Tower": {\n"generate/lods": 2\n}\n}\n}\n')
        commit()
        run(mixed, 0, "1 checked")
        git("reset", "--hard", mixed)
        put("scene.gltf.import", disabled + '_subresources={"meshes": {"Tower": {"generate/lods": 2, "lods/normal_merge_angle": 60.0, "lods/normal_split_angle": 25.0}}}\n')
        commit()
        run(mixed, 0, "1 checked")
        git("reset", "--hard", good)
        (root / "source/.gdignore").unlink()
        (root / "source/.gdignore").mkdir()
        (root / "source/.gdignore/keep").write_text("", encoding="utf-8")
        commit()
        run(good, 1, "Missing regular import preset")
        run("missing-ref", 1, "Check --base and fetch full history")
        shallow = root / "shallow"
        git("clone", "--depth", "1", root.as_uri(), str(shallow))
        result = subprocess.run([sys.executable, str(HERE / "pipeline.py"),
                                 "check-changed-imports", "--base", base],
                                cwd=shallow, capture_output=True, text=True, timeout=15)
        require(result.returncode == 1 and "git fetch --unshallow" in result.stderr,
                f"Shallow checkout failed without guidance: {result}")
    print("ART IMPORT CHANGE GATE FIXTURE PASS (18 scenarios)")


if __name__ == "__main__":
    main()
