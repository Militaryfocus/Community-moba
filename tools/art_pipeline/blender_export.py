"""Run inside headless Blender. Never saves or modifies the input .blend."""
import argparse
import json
from pathlib import Path
import sys

import bpy


def image_node(nodes, path, *, linear):
    if path.suffix.casefold() != ".png":
        raise ValueError(f"Baked texture must be a PNG: {path}")
    image = bpy.data.images.load(str(path), check_existing=False)
    image.colorspace_settings.name = "Non-Color" if linear else "sRGB"
    image.pack()
    node = nodes.new("ShaderNodeTexImage")
    node.image = image
    return node


def apply_baked(material, images, root):
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    nodes.clear()
    output = nodes.new("ShaderNodeOutputMaterial")
    shader = nodes.new("ShaderNodeBsdfPrincipled")
    links.new(shader.outputs["BSDF"], output.inputs["Surface"])
    albedo = image_node(nodes, (root / images["albedo"]).resolve(), linear=False)
    links.new(albedo.outputs["Color"], shader.inputs["Base Color"])
    if "normal" in images:
        normal = image_node(nodes, (root / images["normal"]).resolve(), linear=True)
        tangent = nodes.new("ShaderNodeNormalMap")
        links.new(normal.outputs["Color"], tangent.inputs["Color"])
        links.new(tangent.outputs["Normal"], shader.inputs["Normal"])
    if "orm" in images:
        packed = image_node(nodes, (root / images["orm"]).resolve(), linear=True)
        separate = nodes.new("ShaderNodeSeparateColor")
        links.new(packed.outputs["Color"], separate.inputs["Color"])
        links.new(separate.outputs["Green"], shader.inputs["Roughness"])
        links.new(separate.outputs["Blue"], shader.inputs["Metallic"])
        # Both glTF exporter versions recognize this node interface.
        group = bpy.data.node_groups.get("glTF Settings")
        if group is None:
            group = bpy.data.node_groups.new("glTF Settings", "ShaderNodeTree")
            group.interface.new_socket(name="Occlusion", in_out="INPUT", socket_type="NodeSocketFloat")
        ao = nodes.new("ShaderNodeGroup")
        ao.node_tree = group
        links.new(separate.outputs["Red"], ao.inputs["Occlusion"])


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--job", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    job = json.loads(args.job.read_text(encoding="utf-8"))
    root = args.job.parent
    if job.get("preview_card") is True:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.mesh.primitive_plane_add(size=1.0, calc_uvs=True)
        obj = bpy.context.active_object
        obj.name = "PBR Preview Card"
        name = next(iter(job["baked_materials"]))
        obj.data.materials.append(bpy.data.materials.new(name))
    scene_objects = list(bpy.context.scene.objects)
    meshes = [obj for obj in scene_objects if obj.type == "MESH"]
    if not meshes:
        raise ValueError("The active scene has no mesh")
    for obj in scene_objects:
        for mod in getattr(obj, "modifiers", ()):
            if mod.type == "DECIMATE":
                raise ValueError(f"Forbidden Decimate modifier on {obj.name!r}")
            if obj.type == "MESH" and mod.type != "ARMATURE":
                raise ValueError(f"Unapplied modifier {mod.name!r} ({mod.type}) on {obj.name!r}; "
                                 "apply it in a delivery copy before exporting")
    for material_name, images in sorted(job.get("baked_materials", {}).items()):
        users = [obj for obj in meshes if any(slot.material and slot.material.name == material_name
                                               for slot in obj.material_slots)]
        if not users:
            raise ValueError(f"No active-scene mesh uses material {material_name!r}")
        if any(not obj.data.uv_layers for obj in users):
            raise ValueError(f"Baked textures need UVs on every mesh using {material_name!r}")
        apply_baked(bpy.data.materials[material_name], images, root)

    flags = {
        "filepath": str(args.output), "export_format": "GLB",
        "export_yup": True, "export_apply": False, "export_normals": True,
        "export_texcoords": True, "export_tangents": True,
        "export_draco_mesh_compression_enable": False,
        "export_materials": "EXPORT", "use_active_scene": True,
        "export_animations": True, "export_skins": True, "export_morph": True,
        "export_copyright": job["provenance"]["license"],
    }
    # Blender 4.0 does not offer gltfpack; later versions do. Never opt into it.
    if "export_use_gltfpack" in bpy.ops.export_scene.gltf.get_rna_type().properties.keys():
        flags["export_use_gltfpack"] = False
    if bpy.ops.export_scene.gltf(**flags) != {"FINISHED"}:
        raise RuntimeError("Blender glTF export did not finish")
    print("ART_EXPORT " + bpy.app.version_string)


if __name__ == "__main__":
    main()
