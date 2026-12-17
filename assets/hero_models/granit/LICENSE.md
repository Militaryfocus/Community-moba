# Granit (Гранит)

Original artwork for Community-moba: model, armature, materials, ornaments, and all eight animation clips. No third-party meshes, textures, motion capture, or copyrighted designs were used. Distributed under the repository's license. Blender and Godot are tools only; their own software licenses do not apply to the exported artwork.

`granit_build.py` is the reproducible Blender 4.3.2 source. It uses the project’s existing Ratibor mesh-building and rigging approach, but no geometry, textures, or animation data from the Ratibor model. The granite grain texture is deterministically generated and embedded. Run `blender -b -t 3 --python granit_build.py` beside the source to produce the GLB and the optional studio preview.
