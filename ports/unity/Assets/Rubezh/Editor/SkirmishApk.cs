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
    public static class SkirmishApk
    {
        private const string Imported = "Assets/Rubezh/Imported/";
        private const string Generated = "Assets/Rubezh/Generated";
        private const string ScenePath = Generated + "/SkirmishQA.unity";
        private static readonly string[] Roster =
        {
            "granit", "strizh", "iskra", "tikhon", "lada",
            "ratibor", "gorn", "omela", "mgla", "strizh"
        };

        // Open with an active Android target; the batch-mode -buildTarget switch handles import settings.
        public static void BuildAndroid()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Run the editor with -buildTarget Android.");
            CreateScene();
            const string appId = "ru.moblg.arena.unityqa";
            PlayerSettings.productName = "Arena Rubezha Unity QA";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, appId);
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.useCustomKeystore = false; // QA signing only; do not touch release keys.
            EditorUserBuildSettings.buildAppBundle = false;
            var output = Environment.GetEnvironmentVariable("RUBEZH_QA_APK");
            if (string.IsNullOrWhiteSpace(output)) output = "Builds/Arena-Rubezha-Unity-Skirmish-QA.apk";
            output = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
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
            view.mapJson = Require<TextAsset>(Imported + "data/balance/map.json");
            view.progressionJson = Require<TextAsset>(Imported + "data/balance/progression.json");
            view.creepJson = Require<TextAsset>(Imported + "data/balance/creep.json");
            view.towerJson = Require<TextAsset>(Imported + "data/balance/tower.json");
            view.coreJson = Require<TextAsset>(Imported + "data/balance/core.json");
            view.heroJson = new TextAsset[Roster.Length];
            view.avatars = new GameObject[Roster.Length];
            for (var i = 0; i < Roster.Length; i++)
            {
                var id = Roster[i];
                view.heroJson[i] = Require<TextAsset>(Imported + $"data/balance/hero_{id}.json");
                // glTFast's editor importer uses the original GLB; no proxy substitutions for heroes.
                var modelPath = Imported + $"assets/hero_models/{id}/{id}.glb";
                // Unity can retain the failed artifact from an older importer. Retry the original file once.
                if (AssetDatabase.LoadAssetAtPath<GameObject>(modelPath) == null)
                    AssetDatabase.ImportAsset(modelPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                view.avatars[i] = Require<GameObject>(modelPath);
                if (view.avatars[i].GetComponentInChildren<SkinnedMeshRenderer>(true) == null)
                    throw new BuildFailedException($"Skinned original model did not import: {id}");
            }

            var map = JsonUtility.FromJson<SkirmishView.Map>(view.mapJson.text);
            var cameraObject = new GameObject("Battle Camera") { tag = "MainCamera" };
            view.battleCamera = cameraObject.AddComponent<Camera>();
            view.battleCamera.orthographic = true;
            view.battleCamera.orthographicSize = 9.5f;
            view.battleCamera.clearFlags = CameraClearFlags.SolidColor;
            view.battleCamera.backgroundColor = new Color(.06f, .09f, .12f);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.intensity = 1.15f;
            sun.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            RenderSettings.ambientLight = new Color(.48f, .51f, .57f);
            RenderSettings.ambientMode = AmbientMode.Flat;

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
            view.fieldMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            view.fieldMarker.name = "Iskra field marker";
            UnityEngine.Object.DestroyImmediate(view.fieldMarker.GetComponent<Collider>());
            view.fieldMarker.GetComponent<MeshRenderer>().sharedMaterial = glow;
            view.fieldMarker.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            view.fieldMarker.SetActive(false);

            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "QA collision floor";
            floor.transform.position = new Vector3(0, -.2f, 0);
            floor.transform.localScale = new Vector3(2 * map.half_width, .4f, 2 * map.half_length);
            Tint(floor, "Floor", new Color(.20f, .28f, .25f));
            view.creepTeam0 = Marker("QATeamBlue", new Color(.22f, .62f, .97f));
            view.creepTeam1 = Marker("QATeamRed", new Color(.98f, .28f, .26f));
            view.creepPrefabs = new[]
            {
                RequireCreep("creep_blue"), RequireCreep("creep_red")
            };
            view.structureMarkers = new GameObject[map.towers.Length + 2];
            for (int i = 0; i < map.towers.Length; i++)
            {
                var t = map.towers[i];
                view.structureMarkers[i] = Rock(t.pos, t.radius, 2.4f, t.team == 0 ? view.creepTeam0 : view.creepTeam1);
            }
            var neutral = Marker("Neutral", new Color(.30f, .36f, .43f));
            Rock(map.strazh.pos, map.strazh.radius, 1.15f, neutral);
            foreach (var s in map.stones) Rock(s.pos, s.radius, .7f, neutral);
            view.structureMarkers[map.towers.Length] =
                Rock(new[] { 0f, -map.core_z }, map.core_radius, 2f, view.creepTeam0);
            view.structureMarkers[map.towers.Length + 1] =
                Rock(new[] { 0f, map.core_z }, map.core_radius, 2f, view.creepTeam1);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new BuildFailedException("Could not save the QA scene.");
            AssetDatabase.SaveAssets();
        }

        private static GameObject RequireCreep(string name)
        {
            string path = Imported + "ports/unity/Art/Creeps/" + name + ".glb";
            // glTFast's editor importer defaults to Mecanim; the QA runtime uses Animation.
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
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
            if (prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) == null)
                throw new BuildFailedException($"Missing skinned creep model: {name}");
            var animation = prefab.GetComponentInChildren<Animation>(true);
            foreach (string clip in new[] { "idle", "run", "attack", "death" })
                if (animation == null || animation.GetClip(clip) == null)
                    throw new BuildFailedException($"Missing animation: {name}/{clip}");
            return prefab;
        }

        private static T Require<T>(string path) where T : UnityEngine.Object
        {
            var value = AssetDatabase.LoadAssetAtPath<T>(path);
            if (value == null) throw new BuildFailedException($"Missing or invalid asset: {path}");
            return value;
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

        private static void Tint(GameObject obj, string name, Color color) =>
            obj.GetComponent<MeshRenderer>().sharedMaterial = Marker(name, color);

        private static GameObject Rock(float[] pos, float radius, float height, Material mat)
        {
            var obj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            obj.name = "QA map obstacle";
            obj.transform.position = new Vector3(pos[0], height * .5f, pos[1]);
            obj.transform.localScale = new Vector3(radius * 2f, height * .5f, radius * 2f);
            obj.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return obj;
        }
    }
}
