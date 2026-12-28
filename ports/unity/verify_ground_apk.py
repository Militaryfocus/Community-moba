"""QA for the Android player, after shader stripping. Run with UnityPy 1.25.2 and lz4."""
import argparse
from pathlib import Path
import re
import struct
import zipfile


def require(condition, message):
    if not condition:
        raise ValueError(message)


def asset(archive, filename):
    prefix = 'assets/bin/Data/' + filename
    if prefix in archive.namelist():
        return archive.read(prefix)
    parts = [int(name[len(prefix + '.split'):]) for name in archive.namelist()
             if name.startswith(prefix + '.split')]
    require(parts and sorted(parts) == list(range(len(parts))), 'Missing chunks of ' + filename)
    return b''.join(archive.read(prefix + '.split' + str(i)) for i in range(len(parts)))


def load_player_assets(env, archive):
    # Older APKs enter the arena directly. Newer builds share the atlas and
    # translations with a small first scene. Keep both sets of references live.
    two_scenes = any(re.fullmatch(r'assets/bin/Data/(?:level1|sharedassets1\.assets)(?:\.split\d+)?', name)
                     for name in archive.namelist())
    names = ['level0', 'sharedassets0.assets']
    if two_scenes:
        names.extend(('level1', 'sharedassets1.assets'))
    for name in names + ['globalgamemanagers.assets']:
        env.load_file(asset(archive, name), name=name)
    return 'level1' if two_scenes else 'level0'


def verify(path):
    import lz4.block
    import UnityPy

    env = UnityPy.Environment()
    with zipfile.ZipFile(path) as apk:
        arena_level = load_player_assets(env, apk)
    # Incremental Unity builds can keep a stale vertex stream when
    # replacing an existing skinned mesh with a larger one.
    heroes = set()
    for obj in env.objects:
        if obj.type.name != 'Mesh' or not obj.peek_name().startswith('Vanguard-'):
            continue
        mesh = obj.read()
        size = mesh.m_VertexData.m_VertexCount
        require(size > 0 and len(mesh.m_SubMeshes) == 1, mesh.m_Name + ' invalid mesh')
        part = mesh.m_SubMeshes[0]
        fmt = '<I' if mesh.m_IndexFormat == 1 else '<H'
        raw = bytes(mesh.m_IndexBuffer)
        require(len(raw) >= part.firstByte + part.indexCount * struct.calcsize(fmt)
                and part.indexCount > 0 and part.indexCount % 3 == 0, mesh.m_Name + ' index buffer')
        section = raw[part.firstByte:part.firstByte + part.indexCount * struct.calcsize(fmt)]
        limit = max(idx for idx, in struct.iter_unpack(fmt, section)) + part.baseVertex
        require(limit < size and part.firstVertex + part.vertexCount <= size,
                f'{mesh.m_Name} references {limit}, vertex count {size}')
        if len(mesh.m_BindPose) > 9:
            heroes.add(mesh.m_Name)
    require(len(heroes) == 7, 'Expected seven armoured heroes')
    print('VANGUARD_BUFFERS_OK', len(heroes), 'heroes')
    grounds = [o.read() for o in env.objects if o.type.name == 'MeshRenderer'
               and o.assets_file.name == arena_level
               and o.read().m_GameObject.deref().peek_name().startswith('Jade-Ground-')]
    require(len(grounds) == 36, 'Incomplete ground')
    materials = {(m.m_FileID, m.m_PathID) for r in grounds for m in r.m_Materials}
    require(len(materials) == 1 and all(r.m_Enabled and len(r.m_Materials) == 1 for r in grounds),
            'Ground material missing or mixed')
    mat = grounds[0].m_Materials[0].read()
    slot = dict(mat.m_SavedProperties.m_TexEnvs)['_MainTex']
    tex = slot.m_Texture.read()
    require(tex.m_Name == 'JadeRift' and tex.m_Width == tex.m_Height == 3072 and
            tex.m_MipCount == 12 and len(tex.get_image_data()) == tex.m_CompleteImageSize > 0,
            'Invalid ground texture in player')
    shader = mat.m_Shader.read()
    require(shader.m_ParsedForm.m_Name == 'Rubezh/JadeGround', 'Wrong ground shader')
    # A default vertex-colour pass can still have the correct shader name,
    # texture slot, meshes and UVs. Inspect the actual Android programs.
    for platform, label in ((9, 'GLES3'), (18, 'Vulkan')):
        idx = shader.platforms.index(platform)
        chunks = zip(shader.offsets[idx], shader.compressedLengths[idx],
                     shader.decompressedLengths[idx], strict=True)
        program = b''.join(lz4.block.decompress(bytes(shader.compressedBlob[p:p+n]),
                                              uncompressed_size=size) for p, n, size in chunks)
        for uniform in (b'_MainTex', b'_JadeVisibility', b'_JadeSightUV'):
            require(uniform in program, f'{label} has no {uniform.decode()} binding')
        if platform == 9:
            fragments = re.findall(rb'#ifdef FRAGMENT(.*?)(?=\x00|#ifdef VERTEX|$)', program, re.S)
            require(len(fragments) >= 2, 'Expected both terrain quality variants')
            for fragment in fragments:
                for source in (b'_MainTex', b'_JadeVisibility'):
                    require(re.search(rb'texture\s*\(\s*' + source + rb'\s*,', fragment),
                            f'GLES3 fragment skips {source.decode()}')
        print(label, len(program), 'bytes, terrain and visibility present')
    print('JADE_GROUND_APK_OK', len(grounds), 'patches')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('apk', type=Path)
    verify(parser.parse_args().apk)
