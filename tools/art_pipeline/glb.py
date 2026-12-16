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
                and textures[slots["mr"]["index"]]["source"] == textures[slots["ao"]["index"]]["source"]):
            roles.add("orm")
        name = material.get("name", "")
        require(name not in material_roles or not name, f"Duplicate material name: {name}")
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
            count = vertex.get("count")
            require(type(count) is int and count > 0 and vertex.get("type") == "VEC3", "Invalid positions")
            element(views, vertex.get("bufferView"), "positions view")
            indices = vertex if "indices" not in prim else element(accessors, prim["indices"], "index accessor")
            if indices is not vertex:
                require(indices.get("type") == "SCALAR" and indices.get("componentType") in {5121, 5123, 5125}, "Invalid index accessor type")
                element(views, indices.get("bufferView"), "index view")
            index_count = indices.get("count")
            require(type(index_count) is int and index_count > 0 and index_count % 3 == 0, "Invalid triangle count")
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
