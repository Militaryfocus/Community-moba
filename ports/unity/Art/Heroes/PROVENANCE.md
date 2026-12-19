# Unity hero art pass

The variants are derived from Community-moba's original Ratibor, Iskra, Granit
and Strizh models. The MakeHuman CC0 face dependencies and the repository asset license
remain as documented in each `assets/hero_models/<hero>/LICENSE.md`. These models do not use Mobile Legends
assets. Godot retains the old shared GLBs unchanged and Unity selects these
four variants. Stats, colliders and gameplay effects are unchanged.

- Ratibor: closed steel sallet, chased brass, detailed interleaved mail, breast
  crest and a dark enamel shield field with his original amber ward.
- Iskra: closed neutral lip seam and refined gaze, ivory storm mantle,
  deep peacock coat, silver bracers and reinforced stormglass focus.
- Granit: darker quarried basalt, distinct cut shoulders and gauntlets,
  turquoise mineral seams and a recessed stone face.
- Strizh: pine and sage fabrics, a softer hood profile, pale scarf lining,
  a brooch for the bow sling and limited cinnabar accents.

Reproduce with Blender 4.3.2 and Blender's glTF add-on: copy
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
clip durations and sampled animation values. No rig or clip changes.
