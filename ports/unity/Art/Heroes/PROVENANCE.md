# Unity hero art pass

## Ratibor · Солнечный сокол (Solar Falcon)

The Unity QA model in `ratibor/ratibor.glb` is an original Blender character
from the project's Ratibor_Unity_Source.zip. The new geometry, SolarRig,
three 2048² texture maps and eight clips were authored together. Its 27 joints
and 35,514 triangles are independent of the older Fort Warden. The shield,
spear, plume and cape are part of the skinned model. The existing Ratibor ID,
skill slots, collision and balance are preserved.

`python3 ports/unity/Art/Heroes/Tools/verify_visual_rigs.py` checks the reviewed
export, skin, embedded maps and animation contract. The editor verifies the
imported mesh and clip names before building. The older
`Tools/ratibor_fort_warden.py` only reproduces the archived design.

## Earlier variants

The earlier variants were derived from Community-moba's original Ratibor,
Iskra, Granit and Strizh models. Their MakeHuman CC0 face dependencies and
license are documented in each `assets/hero_models/<hero>/LICENSE.md`.
Unity still uses the Iskra and Strizh variants. Granit's replacement is
documented below. The shared GLBs remain unchanged.

- Iskra: closed neutral lip seam and refined gaze, ivory storm mantle,
  deep peacock coat, silver bracers and reinforced stormglass focus.
- Granit: darker quarried basalt, distinct cut shoulders and gauntlets,
  turquoise mineral seams and a recessed stone face.
- Strizh: pine and sage fabrics, a softer hood profile, pale scarf lining,
  a brooch for the bow sling and limited cinnabar accents.

Reproduce the earlier variants with Blender 4.3.2 and Blender's glTF add-on: copy
`tools/hero_models/iskra/ratibor_head.b85` into an empty output directory,
then set `RUBEZH_ART_OUT` to that directory and run
`blender -b -P ports/unity/Art/Heroes/Tools/ratibor_fort_warden.py`
(or `iskra_stormweaver.py`). Granit needs no separate head source, while
Strizh uses `tools/hero_models/strizh/strizh_head.b85` in the output directory.
Each script produces the skinned GLB and
studio plus battle-angle renders. Studio cameras, lighting and floors
aren't included in the exported GLBs.

`python3 ports/unity/Art/Heroes/Tools/verify_visual_rigs.py` compares the
original and replacement skin joint order, inverse bind matrices, tracks,
clip durations and sampled animation values. Iskra and Strizh retain their original rigs and clips. Granit now uses the separately validated temporary C3 replacement documented below.

# Granit temporary visual asset — 26 December 2026
Status: temporary model approved for game QA by project owner on 26 December 2026. Unity import and local 5x5 PlayMode verified; Android device performance acceptance remains pending.
The presentation model is deliberately replaceable: preserve hero ID granit, existing authoritative game rules, and the clip contract. No gameplay file changes in this work.

## Files
- granit.glb: full 2K PBR asset, 4 skinned LODs, 1 shared rig, 8 animation clips.
- Granit_Temporary_Animated_LODs.blend: editable source (LOD0 visible by default).
- Granit_Animated_Preview_1K.glb: separate LOD0 preview, lower-resolution textures.
- Granit_Animated_360.html: self-contained real preview with 8 selectable clips.
- actual_reimport_qa.json: actual full GLB reimport in Blender.
- export_report.json, granit.validation.json: glTF contract and validator.
- Current art source preserved separately, original material and geometry files remain untouched.

## Stable replacement contract
Project model resolver uses ports/unity/Art/Heroes/granit/granit.glb.
Existing importer requires exactly: idle 2.433333s, run .833333s, attack 1.133333s, hit .566667s, death 1.566667s, ram 1.066667s, stone_skin 1.8s, quake 1.6s.
Legacy Animation; one common skin / skeleton and four matching node names: LOD0_Granit, LOD1_Granit, LOD2_Granit, LOD3_Granit.
Geometry: 34,712 / 17,561 / 7,171 / 2,764 triangles. Two 2048x2048 atlases, each baseColor, normal, ORM (shared metallic/roughness + occlusion), emissive (actual black because this art does not emit).
Scale normalized: ~1.743 m crest, Blender forward -Y / up Z, glTF conversion standard Y-up. Original gameplay collision/body radius not driven by model geometry.
Canonical skeleton 23 body joints, Hand.L and Hand.R anchor grip/props. Temporary fingers remain fixed gripping, weapons and chain follow hand bone rigidly (not dynamic chain extension). Replaceable animation retarget input captured from original project's authorized eight motions, not its old visual mesh.

## Review/test results
- Actual rig poses and 92 sampled motion frames verified on the decomposed pre-LOD rig, no weapon–body or weapon–hand intersections in sampled frames. Body floor clearance >0; chain tip below floor 1.9 mm at one interpolated death frame, explicitly retained minor limitation for temporary asset.
- Optimized gloves actual source 22,486 tris each -> 2,400, <0.93 mm maximum surface deviation and 0 actual weapon overlap on checked pose.
- Final GLB reimport in Blender: actual 8 clips move bones, 40 animation sample times, 160 evaluated LOD mesh snapshots, finite coordinates, common rig and bounds pass.
- glTF validator: 0 errors, 4 standard NODE_SKINNED_MESH_NON_ROOT warnings (identity transforms / shared rig). No tangent errors.
- Unity Legacy import verified all 8 clips, 4 LODs, 2 PBR materials and 160 skinned samples. Actual local Unity PlayMode completed 1800 ticks with zero gameplay errors. Local ARM64 APK built and installed, but Android emulator System UI stalled; physical Android performance is not certified. LOD3 coarse distant only.

## Source attribution
This work is based on "Medieval Knight | Sculpture | Game ready" by by__Rx (https://sketchfab.com/by__Rx), https://sketchfab.com/3d-models/medieval-knight-sculpture-game-ready-6cdd055b4afa41eb9360dbbfe75c7f10, CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/).
Changes: proportions, fitted armor, recolored original PBR maps, new gloves, original fantasy props, normalization, LODs, atlases and motion retarget.
Hand anatomy: Blender Studio Human Base Meshes v1.4.1 (https://www.blender.org/download/demo-files/), CC0; original independent sculpted contour and grip adapted for gloves.
Property textures: Poly Haven metal_plate_02 and brown_leather, CC0 (https://polyhaven.com/).
Keep attribution with distributed model. Preserve all original source files and workflows for replacement.
