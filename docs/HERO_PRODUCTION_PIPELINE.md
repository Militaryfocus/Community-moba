# Granit temporary visual asset — 26 December 2026
Status: ART ACCEPTED TEMPORARILY by project owner, technical candidate. NOT integrated, NOT Android-tested.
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
- Unity Legacy importer and real Android performance still REQUIRE actual isolated test before production, no claims of 60 FPS. LOD3 coarse distant only.

## Source attribution
This work is based on "Medieval Knight | Sculpture | Game ready" by by__Rx (https://sketchfab.com/by__Rx), https://sketchfab.com/3d-models/medieval-knight-sculpture-game-ready-6cdd055b4afa41eb9360dbbfe75c7f10, CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/).
Changes: proportions, fitted armor, recolored original PBR maps, new gloves, original fantasy props, normalization, LODs, atlases and motion retarget.
Hand anatomy: Blender Studio Human Base Meshes v1.4.1 (https://www.blender.org/download/demo-files/), CC0; original independent sculpted contour and grip adapted for gloves.
Property textures: Poly Haven metal_plate_02 and brown_leather, CC0 (https://polyhaven.com/).
Keep attribution with distributed model. Preserve all original source files and workflows for replacement.


# Granit C3 local integration — QA 2026-12-26
Status: Unity integration verified in isolated Community-moba-gromhard-integration checkout; physical-phone acceptance remains pending. No remote push, merge, production server change, or publication.

- Artist candidate SHA256 f53965a6830c9292549986b4b0ea7da187e79a67bc0ee9d37cf61e5e3a05ca3d. Attribution and replaceable asset workflow in ../REPLACEABLE_ASSET_HANDOFF.md. Original game checkout and prior candidate backup retained.
- 298 staged files; all 19 converted map PNGs byte-identical. Original 28 balance configs and 30 Simulation classes unchanged after LF normalization. No new hook mechanics.
- Unity 6000.3.31f1 glTFast Legacy: all 8 clips, 4 LODs 34712/17561/7171/2764 triangles, 2 PBR materials, 160 sampled skinned meshes, no invalid geometry. Visual renders and actual lobby/arena screenshots in preview/.
- PlayMode actual full game scene 5x5: 1800 ticks, 3482 frames, 61.27s, maximum movement 32.88 units; idle/run/hit/ram/quake/stone_skin observed. Zero game errors; one separate UnityEditor.Search startup exception. attack/death validated as imported animation samples, not observed in this specific 60s run. No physical FPS conclusion.
- Local ARM64 Android APK Arena-Granit-C3-Local-QA.apk, 146411694 bytes (larger than previous public APK); SHA256 7f15f48dfd45057c420103801f4683c6c6fe5ed51812fbcf1f5ea21f7ff8a77e; ru.moblg.arena.unityqa version 0.1.220442997 min SDK25 target36, v2 signature verified, Android Debug cert ae380421fa204de430086a5f6355cefd6ad8753dd97e4ae19dc2dfd21ab79c4c. Do not assume compatibility with public update signer.
- Android 14 x86_64 AVD arm64 native translation: installation and cold activity launch succeeded twice; Unity ARM64 IL2CPP initialization logged on second attempt; both guest environments showed System UI isn't responding with black game screen, so rendered gameplay and performance NOT verified. Both read-only test emulator instances stopped. Physical ARM64-device validation and release APK size optimization/normal signing remain pending.

## Gromhard skill animation iteration (26 Dec 2026)

- Production hero ID remains `granit`; temporary approved artist mesh, material and five non-skill animations remain unchanged. The new editable `Granit_NewSkills_Animated_LODs.blend` and render proofs are in the laptop art workspace `knight-tank/runtime-prep/export/skills_C`. New GLB SHA-256 `e629d040e20000c7708be78aa0bb3e9c53422bdde60a30e871a5905552ace6c0`.
- Legacy animation clip names remain `ram` (hook release at 0.30s, return), `stone_skin` (hammer slam at 0.50s), `quake` (Iron Verdict at 0.80/1.10/1.40s). The other five clips retain exactly matching authored animation curve hashes; LODs 34,712/17,561/7,171/2,764 triangles. The Blender QA sampled 59 weapon/body/hand poses without intersections and reimport sampled 180 evaluated meshes; Khronos zero errors, same four preexisting non-root skinned mesh warnings.
- `hero_granit.json` now configures actual windup, hook flight 8.5 units (plus spawn offset), first enemy hero collision, terrain stop, ground-safe 0.45s pull, hammer AoE stun 1.05s, ultimate root/pull-once and three timed hits. Existing team vision controls VFX, first-hit collision is authoritative, cast interruption prevents delayed attack, and Unity pool draws a chain from the right hand to the projectile or target and back. Recovery animation can crossfade to run after cast lock. No claim of human balance; test the hero in team compositions. Legacy Godot combat fixtures for the old ram/shield/quake are not the current Unity hero contract, while old import/parity fixtures remain separate.
- Unity local scene reimport succeeded: 8 legacy animation clips, 4 skinned LODs, `GROMHARD_LOD_IMPORT_OK`. Actual PlayMode bot 5x5 sample: 2400 ticks, 4529 frames, 83.70 seconds wall time, all three new skill clips observed, 119 frames showing the chain, 0 gameplay errors; one distinct preexisting UnityEditor.Search startup exception. Not a complete match and not physical Android FPS validation. User's previous Android build 0.1.220448448 last reported gameplay at 18.55s, 29.98 FPS; no confirmed process exit reason. Android diagnostics use own-package exit information and bounded memory counters; no raw messages or stack traces, no unsupported assertion that crash is fixed.
- Offline skill VFX is verified in Unity; online projected client supports existing generic projectile/link cues, but full custom remote chain rendering remains a separate network-presentation follow-up.
