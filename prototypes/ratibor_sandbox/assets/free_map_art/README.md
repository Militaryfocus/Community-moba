# Arena environment study: CC0 source manifest

This is additional renderer-only dressing for the existing Rubezh arena. No authoring dimensions,
navigation, collisions, brush visibility, tower behavior, or map balance change.

## Meshes

[Orvakoz, WISPMERE v1.0, free Godot download](https://orvakoz.itch.io/wispmere-enchanted-ruins-kit),
CC0-1.0 (the original notice is in `WISPMERE_LICENSE.txt`). Eight render meshes retain their
source UVs, materials, vertex data and polygons. Optional collider nodes are not imported, since arena
collision is provided by the game. Import-generated LODs are disabled. The original demonstration scripts
and scenes are not used in the game. Original arena towers, cores, animated forest and Guardian remain.

## 1K material sets

[Poly Haven assets are CC0-1.0](https://polyhaven.com/en/license).

| File prefix | Upstream material | Applied to |
| --- | --- | --- |
| lane | [Grass Path 2](https://polyhaven.com/a/grass_path_2) | Main lane and trail dirt |
| forest | [Forest Ground 01](https://polyhaven.com/a/forrest_ground_01) | Woodland floor |
| pavers | [Grassy Cobblestone](https://polyhaven.com/a/grassy_cobblestone) | Pale exterior stone |
| moss | [Mossy Rock](https://polyhaven.com/a/mossy_rock) | Dark stone |
| wood | [Medieval Wood](https://polyhaven.com/a/medieval_wood) | Existing palisades and timber |

Each set contains albedo, OpenGL normal and packed AO/roughness/metal textures. Files are converted
to WebP at their downloaded resolution; albedo is graded for the original palette. The river shader is
project-authored and uses the existing river mesh, texture and shoreline foam.

## Rendering checks

The original 1K dimensions, mipmaps, and lossless pixels are preserved; automatic VRAM compression
is explicitly disabled during import. Each normal texture is marked as a normal map and the shader
uses its R/G channels, before the derivative-dependent seam check. ETC2/ASTC compression trades
precision for GPU memory. Evaluating it requires a side-by-side render and a device measurement;
it is not enabled by these changes.

There are eight shadow-casting prop batches (66 instances), under the map's separate
`FreeMapArt` child rather than the ten-child animation/creature node `Life`. Ruin obelisks stand
at least 5 m from either rune stone, and small decorative grasses are moved away from lane edges.
The river has one animated surface material using the original water texture and separate original
shoreline foam. The water's warp, texture drift and wave each wrap at their own visual period
(two radians-based phases and one repeat UV tile), preserving the same motion and speed without
losing shader precision during long sessions. If an optional prop or texture is missing, the map remains playable with the
original underlying material and an import warning.
