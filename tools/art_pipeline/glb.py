"""Read-only validation of the project's static/animated GLB delivery contract."""
import hashlib
import json
import struct
from pathlib import Path


BLOCKED_EXTENSIONS = {
    "KHR_draco_mesh_compression", "EXT_meshopt_compression",
    "MSFT_lod", "MSFT_texture_dds", "KHR_texture_basisu", "EXT_texture_webp",
}
TEXTURE_ROLES = {"albedo", "normal", "orm"}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def element(rows, index, label):
    require(type(index) is int and 0 <= index < len(rows), f"Invalid {label} index: {index!r}")
    return rows[index]



def records(obj, key):
    value = obj.get(key, [])
    require(isinstance(value, list) and all(isinstance(row, dict) for row in value),
            f"{key} must contain objects")
    return value


def read(path):
    data = Path(path).read_bytes()
    require(len(data) >= 20, "Short GLB header")
    magic, version, declared = struct.unpack_from("<4sII", data)
    require(magic == b"glTF" and version == 2 and declared == len(data), "Invalid GLB 2 header/length")
    chunks = {}
    offset = 12
    while offset < len(data):
        require(offset + 8 <= len(data), "Incomplete chunk header")
        length, kind = struct.unpack_from("<I4s", data, offset)
        offset += 8
        require(length % 4 == 0 and offset + length <= len(data), "Invalid aligned chunk length")
        require(kind in {b"JSON", b"BIN\0"} and kind not in chunks, f"Unexpected chunk {kind!r}")
        chunks[kind] = data[offset:offset + length]
        offset += length
    require(list(chunks) == [b"JSON", b"BIN\0"], "Expected embedded JSON then BIN")
    return json.loads(chunks[b"JSON"].decode("utf-8")), chunks[b"BIN\0"], hashlib.sha256(data).hexdigest(), len(data)


def geometry_count(accessor, views, *, positions):
    label = "positions" if positions else "indices"
    components = {5126: 4} if positions else {5121: 1, 5123: 2, 5125: 4}
    component = accessor.get("componentType")
    count, offset = accessor.get("count"), accessor.get("byteOffset", 0)
    require(type(component) is int and component in components
            and accessor.get("type") == ("VEC3" if positions else "SCALAR")
            and "sparse" not in accessor and not accessor.get("normalized", False),
            f"Unsupported {label} accessor type")
    require(type(count) is int and count > 0 and type(offset) is int and offset >= 0,
            f"Invalid {label} accessor count/offset")
    view = element(views, accessor.get("bufferView"), f"{label} view")
    width = components[component]
    packed = width * (3 if positions else 1)
    stride = view.get("byteStride", packed)
    require(type(stride) is int and stride >= packed and stride % width == 0
            and ("byteStride" not in view or (positions and stride <= 252 and stride % 4 == 0))
            and offset % width == 0 and (view.get("byteOffset", 0) + offset) % width == 0,
            f"Invalid {label} accessor stride/alignment")
    require(offset + (count - 1) * stride + packed <= view["byteLength"],
            f"{label.capitalize()} accessor span exceeds buffer view")
    return count


def inspect(path, required=None):
    doc, binary, digest, byte_count = read(path)
    require(isinstance(doc, dict) and isinstance(doc.get("asset"), dict)
            and doc["asset"].get("version") == "2.0", "Not glTF 2.0")
    extensions = set()
    for key in ("extensionsUsed", "extensionsRequired"):
        names = doc.get(key, [])
        require(isinstance(names, list) and all(isinstance(name, str) for name in names),
                f"{key} must contain extension names")
        extensions.update(names)
    require(not (extensions & BLOCKED_EXTENSIONS), f"Unsupported pipeline extensions: {sorted(extensions & BLOCKED_EXTENSIONS)}")
    buffers = records(doc, "buffers")
    require(len(buffers) == 1 and "uri" not in buffers[0], "All buffers must be embedded")
    declared = buffers[0].get("byteLength", -1)
    require(type(declared) is int and 0 < declared <= len(binary) <= declared + 3, "Invalid binary buffer length")
    views = records(doc, "bufferViews")
    for view in views:
        start, length = view.get("byteOffset", 0), view.get("byteLength", 0)
        require(view.get("buffer") == 0 and type(start) is int and type(length) is int
                and start >= 0 and length > 0 and start + length <= declared, "Buffer view is outside binary buffer")
    images = records(doc, "images")
    image_bytes = 0
    for image in images:
        require("uri" not in image, "External/data-URI images are not allowed")
        view = element(views, image.get("bufferView"), "image view")
        start, length = view.get("byteOffset", 0), view["byteLength"]
        prefix = binary[start:start + min(length, 8)]
        valid = image.get("mimeType") == "image/png" and prefix == b"\x89PNG\r\n\x1a\n"
        valid |= image.get("mimeType") == "image/jpeg" and prefix.startswith(b"\xff\xd8\xff")
        require(valid, f"Invalid embedded PNG/JPEG: {image.get('name', '')}")
        image_bytes += length
    textures = records(doc, "textures")
    for texture in textures:
        element(images, texture.get("source"), "embedded image")
    image_sources = [texture.get("source") for texture in textures]
    materials = records(doc, "materials")
    material_roles = {}
    for material in materials:
        pbr = material.get("pbrMetallicRoughness", {})
        slots = {"albedo": pbr.get("baseColorTexture"), "normal": material.get("normalTexture"),
                 "mr": pbr.get("metallicRoughnessTexture"), "ao": material.get("occlusionTexture")}
        for texture in slots.values():
            if texture is not None:
                element(textures, texture.get("index"), "material texture")
        roles = {role for role in ("albedo", "normal") if slots[role] is not None}
        if (slots["mr"] is not None and slots["ao"] is not None
                and image_sources[slots["mr"]["index"]] == image_sources[slots["ao"]["index"]]):
            roles.add("orm")
        name = material.get("name")
        require(isinstance(name, str) and name.strip(), "Material needs a nonempty name")
        require(name not in material_roles, f"Duplicate material name: {name}")
        material_roles[name] = sorted(roles)

    used = set()
    primitives = vertices = triangles = 0
    accessors = records(doc, "accessors")
    meshes = records(doc, "meshes")
    for mesh in meshes:
        for prim in records(mesh, "primitives"):
            require(prim.get("mode", 4) == 4, "Only triangle meshes are accepted")
            attrs = prim.get("attributes", {})
            vertex = element(accessors, attrs.get("POSITION"), "vertex accessor")
            count = geometry_count(vertex, views, positions=True)
            index_count = count if "indices" not in prim else geometry_count(
                element(accessors, prim["indices"], "index accessor"), views, positions=False)
            require(index_count % 3 == 0, "Invalid triangle count")
            if "material" in prim:
                material = element(materials, prim["material"], "primitive material")
                name = material.get("name", "")
                used.add(name)
                for role in material_roles[name]:
                    require("TEXCOORD_0" in attrs or "TEXCOORD_1" in attrs, f"{name}: {role} has no UVs")
                if "normal" in material_roles[name]:
                    require("NORMAL" in attrs, f"{name}: normal map requires vertex normals")
            primitives += 1
            vertices += count
            triangles += index_count // 3
    require(primitives > 0 and records(doc, "scenes"), "Expected at least one scene and one mesh primitive")
    for name, requested in (required or {}).items():
        require(name in used, f"Expected material not used by a primitive: {name}")
        missing = set(requested) - set(material_roles[name])
        require(not missing, f"{name}: missing embedded roles {sorted(missing)}")
    return {"bytes": byte_count, "sha256": digest, "meshes": len(meshes), "primitives": primitives,
            "vertices": vertices, "triangles": triangles, "images": len(images), "image_bytes": image_bytes,
            "materials": material_roles, "animations": len(doc.get("animations", [])),
            "skins": len(doc.get("skins", [])), "extensions": sorted(extensions)}
