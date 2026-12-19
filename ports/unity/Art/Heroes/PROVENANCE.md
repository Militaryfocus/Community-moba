# Unity hero art pass

The two variants are derived from Community-moba's original Ratibor and Iskra
models. The MakeHuman CC0 face dependencies and the repository asset license
remain as documented in `assets/hero_models/ratibor/LICENSE.md` and
`assets/hero_models/iskra/LICENSE.md`. These models do not use Mobile Legends
assets. Godot retains the old shared GLBs unchanged and Unity selects these
two variants. Stats, colliders and gameplay effects are unchanged.

- Ratibor: closed steel sallet, chased brass, detailed interleaved mail, breast
  crest and a dark enamel shield field with his original amber ward.
- Iskra: closed neutral lip seam and refined gaze, ivory storm mantle,
  deep peacock coat, silver bracers and reinforced stormglass focus.

Reproduce with Blender 4.3.2 and Blender's glTF add-on: copy
`tools/hero_models/iskra/ratibor_head.b85` into an empty output directory,
then set `RUBEZH_ART_OUT` to that directory and run
`blender -b -P ports/unity/Art/Heroes/Tools/ratibor_fort_warden.py`
(or `iskra_stormweaver.py`). Each script produces the skinned GLB and
studio plus battle-angle renders. Studio cameras, lighting and floors
aren't included in the exported GLBs.

`python3 ports/unity/Art/Heroes/Tools/verify_visual_rigs.py` compares the
original and replacement skin joint order, inverse bind matrices, tracks,
clip durations and sampled animation values. No rig or clip changes.
