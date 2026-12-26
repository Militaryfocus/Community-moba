using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // This is an actual imported Unity model render for visual QA,
        // not a gameplay screenshot or evidence of device frame rate.
        public static void CaptureGromhardPreview()
        {
            CreateScene();
            var output = Environment.GetEnvironmentVariable("RUBEZH_GROMHARD_PREVIEW_DIR");
            if (string.IsNullOrWhiteSpace(output))
                throw new BuildFailedException("Set RUBEZH_GROMHARD_PREVIEW_DIR.");
            Directory.CreateDirectory(output);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var prefab = Require<GameObject>(Generated + "/GromhardMobile.prefab");
            var actor = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var animation = actor.GetComponentInChildren<Animation>(true);
            var lod = actor.GetComponent<LODGroup>();
            if (animation == null || lod == null)
                throw new BuildFailedException("Gromhard preview lacks animation or LOD.");
            foreach (var renderer in actor.GetComponentsInChildren<Renderer>(true))
                foreach (var m in renderer.sharedMaterials)
                {
                    Debug.Log($"GROMHARD_MAT {m.name} shader={m.shader.name} supported={m.shader.isSupported} keywords={string.Join(",",m.shaderKeywords)}");
                    foreach (var prop in new[] {"baseColorTexture","normalTexture","metallicRoughnessTexture","occlusionTexture","emissiveTexture"})
                    {
                        if (!m.HasProperty(prop)) { Debug.Log($"GROMHARD_TEX {prop}=NO_PROPERTY"); continue; }
                        var t=m.GetTexture(prop);
                        Debug.Log($"GROMHARD_TEX {prop}={(t==null ? "NULL" : t.name+" "+t.width+"x"+t.height)}");
                    }
                    if(m.HasProperty("emissiveFactor")) Debug.Log("GROMHARD_EMISSION="+m.GetColor("emissiveFactor"));
                }
            var camera = new GameObject("QA Camera").AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.075f,.085f,.105f);
            camera.fieldOfView = 30f;
            camera.nearClipPlane = .03f;
            camera.farClipPlane = 30f;
            var key = new GameObject("QA Key").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.3f;
            key.color = new Color(1f,.91f,.80f);
            key.transform.rotation = Quaternion.Euler(45,-35,0);
            var fill = new GameObject("QA Fill").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = .55f;
            fill.color = new Color(.67f,.80f,1f);
            fill.transform.rotation = Quaternion.Euler(30,145,0);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.41f,.43f,.47f);

            var idle = animation.GetClip("idle");
            idle.SampleAnimation(animation.gameObject, .4f);
            lod.ForceLOD(0);
            camera.transform.position = new Vector3(2.3f,1.65f,4.1f);
            camera.transform.LookAt(new Vector3(0,.88f,0));
            SaveGromhardCamera(camera, Path.Combine(output,"Gromhard_unity_front.png"), 1024, 1024);
            camera.transform.position = new Vector3(-2.3f,1.65f,-4.1f);
            camera.transform.LookAt(new Vector3(0,.88f,0));
            SaveGromhardCamera(camera, Path.Combine(output,"Gromhard_unity_back.png"), 1024, 1024);
            animation.GetClip("attack").SampleAnimation(animation.gameObject, .52f);
            lod.ForceLOD(0);
            camera.transform.position = new Vector3(2.2f,1.65f,4.8f);
            camera.transform.LookAt(new Vector3(0,.86f,0));
            SaveGromhardCamera(camera, Path.Combine(output,"Gromhard_unity_attack.png"), 1024, 1024);
            idle.SampleAnimation(animation.gameObject, .4f);
            lod.ForceLOD(2);
            camera.orthographic = true;
            camera.orthographicSize = 5.2f;
            camera.transform.position = new Vector3(0,8f,6f);
            camera.transform.LookAt(new Vector3(0,.7f,0));
            SaveGromhardCamera(camera, Path.Combine(output,"Gromhard_unity_moba_size.png"), 1280, 720);
            Debug.Log("GROMHARD_UNITY_VISUALS_OK");
        }

        private static void SaveGromhardCamera(Camera camera, string path, int width, int height)
        {
            var rt = new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);
            var texture = new Texture2D(width,height,TextureFormat.RGBA32,false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture.active = rt;
                texture.ReadPixels(new Rect(0,0,width,height),0,0);
                texture.Apply();
                File.WriteAllBytes(path,texture.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }
    }
}
