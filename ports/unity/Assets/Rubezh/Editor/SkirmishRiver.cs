using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private static Material NewRiverMaterial(string name, Texture texture)
        {
            var shader = Require<Shader>("Assets/Rubezh/Art/MapRiver.shader");
            if (!shader.isSupported) throw new BuildFailedException("Original river shader is not supported.");
            var path = Generated + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else mat.shader = shader;
            mat.SetTexture("_MainTex", texture);
            mat.enableInstancing = false;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // Port of _river and _make_foam in the original map_life.gd.
        private static float RiverCenter(float z) =>
            19.15f + .72f * Mathf.Sin(z * .145f) + .36f * Mathf.Cos(z * .32f);

        private static void CreateRiverFoam()
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var indices = new List<int>();
            for (int side = -1; side <= 1; side += 2)
                for (int edge = -1; edge <= 1; edge += 2)
                    for (int j = -39; j < 39; j++)
                    {
                        float z = j;
                        float x = side * (RiverCenter(z) + edge * 1.15f);
                        float xn = side * (RiverCenter(z + 1) + edge * 1.15f);
                        int i = vertices.Count;
                        // Godot to Unity: reflect only Z; the shader is double-sided.
                        vertices.Add(new Vector3(x - .14f, -.024f, -z));
                        vertices.Add(new Vector3(x + .14f, -.024f, -z));
                        vertices.Add(new Vector3(xn + .14f, -.024f, -z - 1));
                        vertices.Add(new Vector3(xn - .14f, -.024f, -z - 1));
                        uvs.Add(new Vector2(z, 0));
                        uvs.Add(new Vector2(z, 1));
                        uvs.Add(new Vector2(z + 1, 1));
                        uvs.Add(new Vector2(z + 1, 0));
                        indices.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
                    }
            if (vertices.Count != 1248 || indices.Count != 1872)
                throw new BuildFailedException("Original river foam topology changed.");
            var mesh = new Mesh { name = "Original river foam strips", indexFormat = IndexFormat.UInt16,
                vertices = vertices.ToArray(), uv = uvs.ToArray(), triangles = indices.ToArray() };
            mesh.RecalculateBounds();
            if (mesh.bounds.min.z != -39f || mesh.bounds.max.z != 39f ||
                mesh.GetIndexCount(0) != 1872u)
                throw new BuildFailedException("Original river foam extent changed.");
            var meshPath = Generated + "/RiverFoam.asset";
            var previous = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (previous == null) AssetDatabase.CreateAsset(mesh, meshPath);
            else
            {
                EditorUtility.CopySerialized(mesh, previous);
                UnityEngine.Object.DestroyImmediate(mesh);
                mesh = previous;
            }
            var shader = Require<Shader>("Assets/Rubezh/Art/MapRiverFoam.shader");
            if (!shader.isSupported) throw new BuildFailedException("Original river foam shader is not supported.");
            var path = Generated + "/RiverFoam.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else mat.shader = shader;
            mat.enableInstancing = false;
            EditorUtility.SetDirty(mat);
            var obj = new GameObject("Original shoreline foam (render only)");
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            Debug.Log("River foam verified: four strips, 624 triangles, no colliders.");
        }
    }
}
