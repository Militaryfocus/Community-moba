"""Small real Cycles render; fail instead of silently falling back to CPU."""
import argparse
import json
from pathlib import Path
import sys
import tempfile
import time

import bpy
from mathutils import Vector


def args_from_cli():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--device", choices=("cpu", "cuda", "optix"), default="optix")
    p.add_argument("--output", type=Path, help="PNG path; refuses to overwrite an existing file")
    return p.parse_args(sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else [])


def make_scene(device):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 96
    scene.render.resolution_y = 96
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.threads_mode = "FIXED"
    scene.render.threads = 2
    accelerated = []
    if device != "cpu":
        cycles = bpy.context.preferences.addons["cycles"].preferences
        try:
            cycles.compute_device_type = device.upper()
            cycles.refresh_devices()
        except (TypeError, RuntimeError) as exc:
            raise RuntimeError(f"{device.upper()} unavailable; check the NVIDIA graphics driver") from exc
        for item in cycles.devices:
            item.use = item.type == device.upper()
            if item.use:
                accelerated.append(item.name)
        if not accelerated:
            raise RuntimeError(f"No {device.upper()} GPU; refusing a CPU fallback")
        scene.cycles.device = "GPU"
    else:
        scene.cycles.device = "CPU"
    bpy.ops.mesh.primitive_uv_sphere_add()
    obj = bpy.context.object
    mat = bpy.data.materials.new("GPU Smoke Copper")
    mat.use_nodes = True
    shader = mat.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (0.55, 0.18, 0.07, 1)
    shader.inputs["Metallic"].default_value = 0.72
    shader.inputs["Roughness"].default_value = 0.46
    obj.data.materials.append(mat)
    bpy.ops.object.light_add(type="AREA", location=(2, -3, 5))
    light = bpy.context.object
    light.data.energy = 500
    light.data.shape = "DISK"
    light.data.size = 3
    light.rotation_euler = (-light.location).to_track_quat("-Z", "Y").to_euler()
    bpy.ops.object.camera_add(location=(3, -4, 2.5))
    cam = bpy.context.object
    cam.rotation_euler = (Vector((0, 0, 0)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam
    return scene, accelerated


def render(scene, devices, backend, path):
    path = path.resolve()
    if path.suffix.lower() != ".png" or not path.parent.is_dir() or path.exists():
        raise ValueError("Provide a new .png file in an existing output directory")
    scene.render.filepath = str(path)
    started = time.monotonic()
    bpy.ops.render.render(write_still=True)
    image = bpy.data.images.load(str(path), check_existing=False)
    peak = max(image.pixels[i] for i in range(0, len(image.pixels), 4))
    if tuple(image.size) != (96, 96) or peak < 0.05:
        raise RuntimeError("The render did not produce the expected non-black 96×96 PNG")
    print("ART_GPU_SMOKE " + json.dumps({
        "ok": True, "backend": backend, "gpu_names": devices,
        "blender": bpy.app.version_string, "seconds": round(time.monotonic() - started, 3),
        "png_bytes": path.stat().st_size,
    }), flush=True)


def main():
    args = args_from_cli()
    scene, devices = make_scene(args.device)
    if args.output:
        render(scene, devices, args.device, args.output)
    else:
        with tempfile.TemporaryDirectory(prefix="arena-gpu-smoke-") as directory:
            render(scene, devices, args.device, Path(directory) / "smoke.png")


if __name__ == "__main__":
    main()
