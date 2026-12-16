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
