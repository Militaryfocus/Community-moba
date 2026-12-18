# Lane infantry assets

Original Arena Rubezha artwork generated in Blender 4.3.2 for this repository,
under the repository's existing terms. No third-party assets or textures.
Blue Watchman (spear and round shield): 12,092 triangles.
Red Druzhinnik (hatchet and angular shield): 11,812 triangles.
Both models have 9 bones and idle/run/attack/death. GLB skin/animation were
verified by re-importing the exported files into Blender. No LODs are generated.

From this directory, regenerate the assets with
`blender -b -t 6 --python make_creeps.py`. The script also renders a preview and
saves an editable studio .blend; only the two runtime GLBs are staged into Unity.
Run `blender -b --python-exit-code 1 --python verify_creeps.py` to validate them.
