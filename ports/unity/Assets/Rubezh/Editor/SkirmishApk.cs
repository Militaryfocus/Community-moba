using System.Linq;
using System;
using System.IO;
using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private const string Imported = "Assets/Rubezh/Imported/";
        private const string Generated = "Assets/Rubezh/Generated";
        private const string ScenePath = Generated + "/SkirmishQA.unity";
        [Serializable] private sealed class Catalog { public string[] order = Array.Empty<string>(); }
        // Open with an active Android target; the batch-mode -buildTarget switch handles import settings.
        public static void BuildAndroid()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Run the editor with -buildTarget Android.");
            CreateScene();
            CreateStartupScene();
            const string appId = "ru.moblg.arena.unityqa";
            PlayerSettings.productName = "Arena Rubezha Unity QA";
            PlayerSettings.enableFrameTimingStats = true; // QA CPU/GPU timings on supported devices.
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, appId);
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // QA APKs use the same package and existing test signing key. A
            // monotonic Android versionCode makes ordinary update-in-place possible.
            // Seconds since 2020 keep values below the Play versionCode ceiling.
            long versionCode = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1577836800L;
            var declaredCode = Environment.GetEnvironmentVariable("RUBEZH_QA_VERSION_CODE");
            if (!string.IsNullOrEmpty(declaredCode) &&
                !long.TryParse(declaredCode, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out versionCode))
                throw new BuildFailedException("Invalid RUBEZH_QA_VERSION_CODE.");
            if (versionCode < 1 || versionCode > 2100000000L)
                throw new BuildFailedException("QA versionCode is outside Android bounds.");
            PlayerSettings.Android.bundleVersionCode = (int)versionCode;
            PlayerSettings.bundleVersion = "0.1." + versionCode.ToString(System.Globalization.CultureInfo.InvariantCulture);

            PlayerSettings.Android.useCustomKeystore = false; // QA signing only; do not touch release keys.
            EditorUserBuildSettings.buildAppBundle = false;
            var output = Environment.GetEnvironmentVariable("RUBEZH_QA_APK");
            if (string.IsNullOrWhiteSpace(output)) output = "Builds/Arena-Rubezha-Unity-Skirmish-QA.apk";
            output = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { StartupScenePath, ScenePath },
                locationPathName = output,
                target = BuildTarget.Android
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException(report.summary.result.ToString());
            Debug.Log($"RUBEZH_QA_APK_OK {report.summary.totalSize} {output}");
        }

        [MenuItem("Arena Rubezha/Create offline skirmish QA scene")]
        public static void CreateScene()
        {
            if (!AssetDatabase.IsValidFolder(Generated))
                AssetDatabase.CreateFolder("Assets/Rubezh", "Generated");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var view = new GameObject("Skirmish QA").AddComponent<SkirmishView>();
            SetupNeutralArt(view);
            view.botJson = Require<TextAsset>(Imported + "data/balance/bot.json");
            view.economyJson = Require<TextAsset>(Imported + "data/balance/economy.json");
            view.itemsJson = Require<TextAsset>(Imported + "data/balance/items.json");
            view.bountyJson = Require<TextAsset>(Imported + "data/balance/bounty.json");
            view.upgradeJson = Require<TextAsset>(Imported + "ports/unity/Art/Map/upgrade_choices.json");
            view.recallJson = Require<TextAsset>(Imported + "data/balance/recall.json");
            view.controlJson = Require<TextAsset>(Imported + "data/balance/control.json");
            view.minimapJson = Require<TextAsset>(Imported + "ports/unity/Art/Map/arena_three_minimap.json");
            view.mapJson = Require<TextAsset>(Imported + "ports/unity/Art/Map/arena_three_lane.json");
            view.prologueTextsCsv = Require<TextAsset>(Imported + "prototypes/ratibor_sandbox/i18n/prologue.csv");
            view.skillTrialsJson = Require<TextAsset>(Imported + "ports/unity/skill-lab/results.json");
            view.lobbyTexts = Require<TextAsset>(Imported + "ports/unity/Art/Map/lobby.csv");
            // An unlisted test-channel access token is injected only on the QA
            // server. It is not a publishing credential and never enters Git.
            var channel = Environment.GetEnvironmentVariable("RUBEZH_QA_CHANNEL_TOKEN");
            if (!string.IsNullOrEmpty(channel))
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(channel, @"\A[0-9a-f]{32}\z"))
                    throw new BuildFailedException("Invalid QA update channel token.");
                var channelPath = Generated + "/ArenaUpdateChannel.txt";
                File.WriteAllText(channelPath, channel);
                AssetDatabase.ImportAsset(channelPath, ImportAssetOptions.ForceSynchronousImport);
                view.arenaUpdateChannel = Require<TextAsset>(channelPath);
            }
            else
            {
                var oldChannel = Generated + "/ArenaUpdateChannel.txt";
                if (AssetDatabase.LoadAssetAtPath<TextAsset>(oldChannel) != null)
                    AssetDatabase.DeleteAsset(oldChannel);
            }

            view.trainingJson = Require<TextAsset>(Imported + "data/balance/training.json");
            view.guardianJson = Require<TextAsset>(Imported + "data/balance/strazh.json");
            view.textsCsv = Require<TextAsset>(Imported + "data/translations/texts.csv");
            view.guardianTextsCsv = Require<TextAsset>(Imported + "ports/unity/Art/Map/guardian_objectives.csv");
            view.progressionJson = Require<TextAsset>(Imported + "data/balance/progression.json");
            view.creepJson = Require<TextAsset>(Imported + "data/balance/creep.json");
            view.towerJson = Require<TextAsset>(Imported + "data/balance/tower.json");
            view.coreJson = Require<TextAsset>(Imported + "data/balance/core.json");
            var roster = JsonUtility.FromJson<Catalog>(Require<TextAsset>(Imported + "data/balance/heroes.json").text).order;
            if (roster.Length < 10 || roster.Distinct().Count()!=roster.Length)
                throw new BuildFailedException("Incomplete or duplicate hero catalog.");
            view.heroJson = new TextAsset[roster.Length];
            view.avatars = new GameObject[roster.Length];
            for (var i = 0; i < roster.Length; i++)
            {
                var id = roster[i];
                view.heroJson[i] = Require<TextAsset>(Imported + $"data/balance/hero_{id}.json");
                var modelPath = Imported + (id == "ratibor" || id == "iskra" || id == "granit" || id == "strizh"
                    ? $"ports/unity/Art/Heroes/{id}/{id}.glb"
                    : $"assets/hero_models/{id}/{id}.glb");
                view.avatars[i] = RequireAnimatedModel(modelPath, id,
                    new[] { "idle", "run", "attack", "hit", "death" }.Concat(SkirmishView.OriginalSkillClips(id)).ToArray(), 8);
            }

            var map = JsonUtility.FromJson<SkirmishView.Map>(view.mapJson.text);
            var cameraObject = new GameObject("Battle Camera") { tag = "MainCamera" };
            view.battleCamera = cameraObject.AddComponent<Camera>();
            view.edgeFilter=cameraObject.AddComponent<ArenaEdgeFilter>();
            view.edgeFilter.filter=JadeMaterial("ArenaEdges");
            view.edgeFilter.enabled=false;
            cameraObject.AddComponent<AudioListener>();
            ConfigureCombatAudio(view);
            view.battleCamera.orthographic = false;
            view.battleCamera.fieldOfView = 36f;
            view.battleCamera.clearFlags = CameraClearFlags.SolidColor;
            view.battleCamera.backgroundColor = new Color(.06f, .09f, .12f);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.intensity = 1.15f;
            sun.color = new Color(1f, .91f, .78f);
            sun.shadowStrength = .74f;
            sun.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            view.riftSun=sun;
            RenderSettings.sun=sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.48f, .57f, .69f);
            RenderSettings.ambientEquatorColor = new Color(.37f, .45f, .40f);
            RenderSettings.ambientGroundColor = new Color(.26f, .31f, .24f);

            view.boltOrb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            view.boltOrb.name = "Iskra skill projectile";
            view.boltOrb.transform.localScale = Vector3.one * .52f;
            UnityEngine.Object.DestroyImmediate(view.boltOrb.GetComponent<Collider>());
            var glow = Marker("IskraBolt", new Color(.22f, .52f, 1f));
            glow.EnableKeyword("_EMISSION");
            glow.SetColor("_EmissionColor", new Color(.25f, .70f, 2.2f));
            EditorUtility.SetDirty(glow);
            view.boltOrb.GetComponent<MeshRenderer>().sharedMaterial = glow;
            view.boltOrb.SetActive(false);
            view.fieldMarker = FieldRing();

            BuildJadeRift(view, map);
            BuildVanguard(view, roster);
            BuildProcession(view);
            view.enamel=BuildEnamel();
            // The two scenes share a single GPU texture. SavePainting discards the CPU copy.
            var homeArt=new Texture2D(1024,512,TextureFormat.RGBA32,false);
            homeArt.LoadRawTextureData(HomeArtwork.Bake());
            view.homeArt=SavePainting(homeArt,"HomeArt");
            view.footingMaterial=JadeMaterial("JadeFooting");
            view.brushVeilMaterial=JadeMaterial("JadeVeil");
            view.jadeRadiance=JadeMaterial("JadeRadiance");
            ConfigureEnvironmentAudio(view);
            BuildLobbyStage(view);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new BuildFailedException("Could not save the QA scene.");
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureEnvironmentAudio(SkirmishView view)
        {
            const string folder=Imported+"ports/unity/Art/Map/EnvironmentAudio/";
            var audio=view.gameObject.AddComponent<ArenaEnvironmentAudio>();view.environmentAudio=audio;
            audio.wind=Require<AudioClip>(folder+"arena_wind.wav");audio.leaves=Require<AudioClip>(folder+"arena_leaves.wav");
            audio.campWindup=Require<AudioClip>(folder+"camp_windup.wav");audio.campStrike=Require<AudioClip>(folder+"camp_strike.wav");
            audio.turtleWindup=Require<AudioClip>(folder+"turtle_windup.wav");audio.turtleStrike=Require<AudioClip>(folder+"turtle_strike.wav");
            audio.towerImpact=Require<AudioClip>(folder+"tower_impact.wav");audio.towerRubble=Require<AudioClip>(folder+"tower_rubble.wav");
        }

        private static void ConfigureCombatAudio(SkirmishView view)
        {
            var folder = Imported + "ports/unity/Art/Audio";
            var paths = AssetDatabase.FindAssets("t:AudioClip", new[] { folder })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            int expected = 18 + view.heroJson.Length * 3;
            if (paths.Length != expected) throw new BuildFailedException($"Expected {expected} combat clips, found {paths.Length}.");
            var audio = view.gameObject.AddComponent<CombatAudioPlayer>();
            audio.settingsJson = Require<TextAsset>(Imported + "data/balance/combat_audio.json");
            audio.originalClips = new AudioClip[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                if (AssetImporter.GetAtPath(paths[i]) is AudioImporter importer)
                {
                    var setting = importer.defaultSampleSettings;
                    if (setting.compressionFormat != AudioCompressionFormat.PCM ||
                        setting.sampleRateSetting != AudioSampleRateSetting.PreserveSampleRate ||
                        setting.loadType != AudioClipLoadType.DecompressOnLoad)
                    {
                        setting.compressionFormat = AudioCompressionFormat.PCM;
                        setting.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                        setting.loadType = AudioClipLoadType.DecompressOnLoad;
                        importer.defaultSampleSettings = setting;
                        importer.SaveAndReimport();
                    }
                }
                audio.originalClips[i] = Require<AudioClip>(paths[i]);
            }
        }

        private static void CreateMapArt(SkirmishView view, SkirmishView.Map map)
        {
            var painted = AssetDatabase.LoadAssetAtPath<Material>(Generated + "/MapPaint.mat");
            if (painted == null)
            {
                var shader = Require<Shader>("Assets/Rubezh/Art/MapPaint.shader");
                painted = new Material(shader);
                AssetDatabase.CreateAsset(painted, Generated + "/MapPaint.mat");
            }
            var terrain = PlaceMapArt("terrain", new[] { 0f, 0f }, painted);
            ApplyTerrainFinishes(terrain, painted);
            // After glTFast's X reflection, match the Godot world (x,-z) to Unity match space (x,z).
            // Verify that the imported art covers the playable JSON bounds.
            var terrainParts = terrain.GetComponentsInChildren<MeshRenderer>(true);
            if (terrainParts.Length == 0) throw new BuildFailedException("Original terrain has no renderers.");
            var bounds = terrainParts[0].bounds;
            for (int i = 1; i < terrainParts.Length; i++) bounds.Encapsulate(terrainParts[i].bounds);
            if (bounds.min.x > -map.half_width || bounds.max.x < map.half_width ||
                bounds.min.z > -map.half_length || bounds.max.z < map.half_length)
                throw new BuildFailedException($"Original terrain does not cover map: {bounds}");

            var architecture = NewMapMaterial(painted, "OriginalArchitecture", null, 0f, 1f, 2f, .18f);
            architecture.SetFloat("_StoneDetail", .82f);
            EditorUtility.SetDirty(architecture);
            view.creepPrefabs = new[] { RequireCreep("creep_blue"), RequireCreep("creep_red") };
            view.structureMarkers = new GameObject[map.towers.Length + 2];
            for (int i = 0; i < map.towers.Length; i++)
            {
                var t = map.towers[i];
                view.structureMarkers[i] = PlaceMapArt(t.team == 0 ? "tower_blue" : "tower_red", t.pos, architecture);
            }
            view.structureMarkers[map.towers.Length] =
                PlaceMapArt("core_blue", new[] { -map.core_x, -map.core_z }, architecture);
            view.structureMarkers[map.towers.Length + 1] =
                PlaceMapArt("core_red", new[] { map.core_x, map.core_z }, architecture);
            foreach (var s in map.stones)
                PlaceMapArt(s.kind == "heal" ? "healing_stone" : "speed_stone", s.pos, architecture);
            view.guardianModel = PlaceMapArt("guardian_sculpt", map.strazh.pos, null);
            foreach (var a in view.guardianModel.GetComponentsInChildren<Animation>(true)) a.playAutomatically = false;
            CreateWoodland(painted, map.brushes.Length, map.side_paths.Length);
            CreateGuardianCourt(map.strazh.pos, painted);
            CreateFreeMapDressing();
            CreateRiverFoam();
            PolishLandscape(map, painted);
        }

        [Serializable] private sealed class WoodlandBatch
        {
            public string asset;
            public float[] matrices;
        }

        [Serializable] private sealed class Woodland
        {
            public int treeCount, brushCount, trailCount;
            public WoodlandBatch[] batches;
            public float[] trailVertices;
        }

        private static void CreateWoodland(Material paint, int expectedBrushes, int expectedTrails)
        {
            const string mapPort = Imported + "ports/unity/Art/Map/";
            const string forestModels = Imported + "prototypes/ratibor_sandbox/assets/rubezh_forest/";
            var forest = JsonUtility.FromJson<Woodland>(Require<TextAsset>(mapPort + "woodland.json").text);
            if (forest == null || forest.treeCount <= 0 || forest.brushCount != expectedBrushes ||
                forest.trailCount != expectedTrails || forest.batches == null || forest.trailVertices == null ||
                forest.trailVertices.Length == 0 || forest.trailVertices.Length % 24 != 0)
                throw new BuildFailedException("Woodland snapshot does not match the canonical authored map.");

            var trees = NewMapMaterial(paint, "WoodlandCanopy", null, .075f, 2.8f, 0f, .09f);
            var brush = NewMapMaterial(paint, "WoodlandBrush", null, .038f, .9f, 0f, .09f);
            var wood = NewMapMaterial(paint, "WoodlandBark", null, 0f, 2.8f, 2f, .03f);
            wood.SetFloat("_BarkDetail", .72f);
            EditorUtility.SetDirty(wood);
            var root = new GameObject("Original Woodland");
            int treeLeaf = 0, treeWood = 0, brushLeaf = 0, brushWood = 0;
            var prefabs = new System.Collections.Generic.Dictionary<string, GameObject>();
            foreach (var batch in forest.batches)
            {
                var isBrush = batch.asset.StartsWith("brush_", StringComparison.Ordinal);
                var isLeaf = batch.asset.EndsWith("_leaf", StringComparison.Ordinal);
                if (batch.matrices == null || batch.matrices.Length == 0 || batch.matrices.Length % 7 != 0)
                    throw new BuildFailedException("Invalid woodland transform batch: " + batch.asset);
                var material = isLeaf ? (isBrush ? brush : trees) : wood;
                if (!prefabs.TryGetValue(batch.asset, out var prefab))
                {
                    var path = forestModels + batch.asset + ".glb";
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                    prefab = Require<GameObject>(path);
                    prefabs.Add(batch.asset, prefab);
                }
                var group = new GameObject(batch.asset);
                group.transform.SetParent(root.transform, false);
                for (int i = 0; i < batch.matrices.Length; i += 7)
                {
                    var x = batch.matrices;
                    var obj = PrefabUtility.InstantiatePrefab(prefab, group.transform) as GameObject;
                    if (obj == null) throw new BuildFailedException("Could not place " + batch.asset);
                    obj.transform.SetLocalPositionAndRotation(new Vector3(x[i], x[i+1], x[i+2]), Quaternion.Euler(0, x[i+3], 0));
                    obj.transform.localScale = new Vector3(x[i+4], x[i+5], x[i+6]);
                    ApplyPaint(obj, material);
                    // Distant decorative trunks and crowns still render, but
                    // they do not consume the main directional shadow atlas.
                    if (!isBrush && (Mathf.Abs(x[i]) > 21f || Mathf.Abs(x[i+2]) > 37f))
                        foreach (var r in obj.GetComponentsInChildren<MeshRenderer>(true))
                            r.shadowCastingMode = ShadowCastingMode.Off;
                }
                var count = batch.matrices.Length / 7;
                if (isBrush && isLeaf) brushLeaf += count;
                else if (isBrush) brushWood += count;
                else if (isLeaf) treeLeaf += count;
                else treeWood += count;
            }
            if (treeLeaf != forest.treeCount || treeWood != forest.treeCount ||
                brushLeaf != forest.brushCount || brushWood != forest.brushCount)
                throw new BuildFailedException("An original tree or brush part is missing.");

            const string trailTexture = mapPort + "lane_base.png";
            var terrain = NewTerrainPbr("TrailEarth", "lane",
                RequirePbrTexture(trailTexture, false, true), 0f, .02f, .65f, .45f);
            var verts = forest.trailVertices;
            var positions = new Vector3[verts.Length / 8];
            var normals = new Vector3[positions.Length];
            var uv = new Vector2[positions.Length];
            var color = new Color[positions.Length];
            var indices = new int[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                var at = i * 8;
                positions[i] = new Vector3(verts[at], verts[at+1], verts[at+2]);
                normals[i] = Vector3.up;
                uv[i] = new Vector2(verts[at+3], verts[at+4]);
                color[i] = new Color(verts[at+5], verts[at+6], verts[at+7]);
                indices[i] = i % 3 == 1 ? i+1 : i % 3 == 2 ? i-1 : i;
            }
            var dirtMesh = new Mesh { name = "Original Trail Ribbons", vertices = positions, normals = normals, uv = uv, colors = color, triangles = indices };
            dirtMesh.RecalculateTangents();
            if (dirtMesh.tangents.Length != positions.Length)
                throw new BuildFailedException("Missing original trail tangents.");
            dirtMesh.RecalculateBounds();
            var meshPath = Generated + "/TrailEarth.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existing == null) AssetDatabase.CreateAsset(dirtMesh, meshPath);
            else
            {
                EditorUtility.CopySerialized(dirtMesh, existing);
                UnityEngine.Object.DestroyImmediate(dirtMesh);
                dirtMesh = existing;
            }
            var trails = new GameObject("Original forest trail ribbons");
            trails.transform.SetParent(root.transform, false);
            trails.AddComponent<MeshFilter>().sharedMesh = dirtMesh;
            var renderer = trails.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = terrain;
            renderer.receiveShadows = true;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            Debug.Log($"Woodland verified: {forest.treeCount} trees, {forest.brushCount} brushes, {forest.trailCount} trails, {indices.Length / 3} trail triangles");
        }

        private static Material NewMapMaterial(Material source, string name, Texture texture,
            float wind, float bend, float cull, float smooth)
        {
            var path = Generated + "/" + name + ".mat";
            var result = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (result == null)
            {
                result = new Material(source);
                AssetDatabase.CreateAsset(result, path);
            }
            result.enableInstancing = true;
            result.SetTexture("_MainTex", texture);
            result.SetFloat("_Wind", wind);
            result.SetFloat("_BendTop", bend);
            result.SetFloat("_Cull", cull);
            result.SetFloat("_Smoothness", smooth);
            EditorUtility.SetDirty(result);
            return result;
        }

        private static void ApplyPaint(GameObject root, Material paint)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) throw new BuildFailedException($"Missing renderer: {root.name}");
            foreach (var renderer in renderers)
            {
                if (!(renderer is MeshRenderer) ||
                    !renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null ||
                    !filter.sharedMesh.HasVertexAttribute(VertexAttribute.Color))
                    throw new BuildFailedException($"Missing original vertex colors: {root.name}");
                var mats = renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = paint;
                renderer.sharedMaterials = mats;
                renderer.receiveShadows = true;
                renderer.shadowCastingMode = ShadowCastingMode.On;
            }
        }

        private static GameObject PlaceMapArt(string model, float[] pos, Material painted)
        {
            string path = Imported + "prototypes/ratibor_sandbox/assets/rubezh_v2/" + model + ".glb";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var prefab = Require<GameObject>(path);
            var root = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (root == null) throw new BuildFailedException($"Could not place original map asset: {model}");
            root.name = model;
            root.transform.SetPositionAndRotation(new Vector3(pos[0], 0, pos[1]), Quaternion.Euler(0, 180f, 0));
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) throw new BuildFailedException($"Missing renderer: {model}");
            if (painted != null) ApplyPaint(root, painted);
            return root;
        }

        private static GameObject RequireCreep(string name) =>
            RequireAnimatedModel(Imported + "ports/unity/Art/Creeps/" + name + ".glb", name,
                new[] { "idle", "run", "attack", "death" }, 4);

        private static GameObject RequireAnimatedModel(string path, string name, string[] required, int clipCount)
        {
            // glTFast's editor importer defaults to Mecanim; the QA runtime uses Animation.
            if (name == "granit" || name == "ratibor" || AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path);
            if (importer == null)
                throw new BuildFailedException($"Missing importer: {name}");
            using (var serialized = new SerializedObject(importer))
            {
                var method = serialized.FindProperty("importSettings.animationMethod");
                if (method == null)
                    throw new BuildFailedException($"glTFast animation setting unavailable: {name}");
                var legacy = (int)GLTFast.AnimationMethod.Legacy;
                if (method.intValue != legacy)
                {
                    method.intValue = legacy;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    importer.SaveAndReimport();
                }
            }
            var prefab = Require<GameObject>(path);
            var skin = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skin == null)
                throw new BuildFailedException($"Missing skinned model: {name}");
            var animation = prefab.GetComponentInChildren<Animation>(true);
            foreach (string clip in required)
                if (animation == null || animation.GetClip(clip) == null)
                    throw new BuildFailedException($"Missing animation: {name}/{clip}");
            if (animation == null || animation.GetClipCount() != clipCount)
                throw new BuildFailedException($"Expected {clipCount} original animation clips: {name}");
            if (name == "ratibor")
            {
                // Reject a stale Fort Warden prefab even if it has all eight clip names.
                var mesh = skin.sharedMesh;
                if (mesh == null || mesh.subMeshCount != 1 || mesh.GetIndexCount(0) != 106542u ||
                    skin.bones.Length != 27 || skin.bones.Any(bone => bone == null) || skin.sharedMaterial == null)
                    throw new BuildFailedException("Ratibor Solar Falcon: invalid mesh, rig or material");
            }
            Debug.Log($"Animation import verified: {name} ({clipCount} clips)");
            return name == "granit" ? PrepareGromhardLods(prefab, path) : prefab;
        }

        private static T Require<T>(string path) where T : UnityEngine.Object
        {
            var value = AssetDatabase.LoadAssetAtPath<T>(path);
            if (value == null) throw new BuildFailedException($"Missing or invalid asset: {path}");
            return value;
        }

        private static GameObject FieldRing()
        {
            var layout = SkillFieldRingLayout.Create();
            var mesh = new Mesh { name = "Skill field annulus" };
            mesh.vertices = Array.ConvertAll(layout.Vertices, v => new Vector3(v.X, 0, v.Y));
            mesh.triangles = layout.Indices;
            mesh.RecalculateBounds();
            var meshPath = Generated + "/SkillFieldRing.asset";
            var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (savedMesh == null) AssetDatabase.CreateAsset(mesh, meshPath);
            else { EditorUtility.CopySerialized(mesh, savedMesh); UnityEngine.Object.DestroyImmediate(mesh); mesh = savedMesh; }
            var shader = Require<Shader>("Assets/Rubezh/Art/SkillFieldRing.shader");
            var matPath = Generated + "/SkillFieldRing.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = shader;
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetColor("_Color", new Color(.25f, .7f, 1f, SkillFieldRingLayout.Opacity(false)));
            EditorUtility.SetDirty(mat);
            if (mesh.vertexCount != SkillFieldRingLayout.Segments * 2 ||
                mesh.triangles.Length != SkillFieldRingLayout.Segments * 6 ||
                mat.renderQueue != (int)RenderQueue.Transparent || mat.HasProperty("_EmissionColor"))
                throw new BuildFailedException("Invalid transparent skill field ring.");
            var field = new GameObject("Skill field outline");
            field.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = field.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            field.SetActive(false);
            Debug.Log("SKILL_FIELD_RING_OK 96 vertices; 96 triangles; transparent, no filled center");
            return field;
        }

        private static Material Marker(string name, Color color)
        {
            var path = Generated + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            var shader = Shader.Find("Standard");
            if (shader == null) throw new BuildFailedException("Standard shader missing in QA project.");
            mat = new Material(shader) { color = color };
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

    }
}
