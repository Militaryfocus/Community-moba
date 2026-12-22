using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private const string DressingRoot = Imported + "prototypes/ratibor_sandbox/assets/free_map_art/";
        private const string DressingSnapshot = Imported + "ports/unity/Art/Map/free_map_dressing.json";
        private const string DressingSourceHash = "76c15d92b92a33f2a82e33234875ab1d8b9e009c17bc8624fd8c2a8e58792e57";

        [Serializable] private sealed class DressingPlacement
        {
            public string asset;
            public float x, y, z, yaw, scale;
        }

        [Serializable] private sealed class DressingLayout
        {
            public string sourceSha256;
            public DressingPlacement[] placements;
        }

        private static bool IsCollisionProxy(Renderer renderer, Transform root)
        {
            for (var t = renderer.transform; t != null; t = t.parent)
            {
                if (t.name.IndexOf("colonly", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                if (t == root) break;
            }
            var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
            // The original GLBs name their untextured proxy meshes __c0.002.
            return mesh != null && mesh.name.IndexOf("__c0.", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool UsesWispmerePalette(Material material) =>
            material != null && material.name.IndexOf("Wispmere_Palette", StringComparison.Ordinal) >= 0;

        private static Material DressingMaterial(Material palette, string id, Color tint)
        {
            var path = Generated + "/MapDressing-" + id + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(palette);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = palette.shader;
                mat.CopyPropertiesFromMaterial(palette);
            }
            mat.SetColor("_PaletteTint", tint);
            mat.SetFloat("_PaletteEmission", .28f);
            mat.enableInstancing = false; // these are merged cell meshes; GLES-safe.
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // CombineMeshes can change the index buffer/submesh representation on
        // imported GLBs. Copy the original single render primitive explicitly.
        // The build below checks the actual output, not merely the planned count.
        private static Mesh AssembleDressingCell(Mesh source, List<CombineInstance> instances,
            string name, int expectedTriangles)
        {
            var positions = source.vertices;
            var normals = source.normals;
            var uv = source.uv;
            var sourceIndices = source.GetIndices(0);
            if (positions.Length == 0 || normals.Length != positions.Length ||
                uv.Length != positions.Length || sourceIndices.Length % 3 != 0 ||
                sourceIndices.Length != expectedTriangles * 3 / instances.Count ||
                sourceIndices.Any(i => i < 0 || i >= positions.Length))
                throw new BuildFailedException("Original WISPMERE primitive is incomplete: " + name);

            var outPositions = new Vector3[positions.Length * instances.Count];
            var outNormals = new Vector3[outPositions.Length];
            var outUv = new Vector2[outPositions.Length];
            var outIndices = new int[sourceIndices.Length * instances.Count];
            for (var k = 0; k < instances.Count; k++)
            {
                var matrix = instances[k].transform;
                var normalMatrix = matrix.inverse.transpose;
                var reflected = matrix.determinant < 0f;
                int v = k * positions.Length;
                int t = k * sourceIndices.Length;
                for (int j = 0; j < positions.Length; j++)
                {
                    outPositions[v + j] = matrix.MultiplyPoint3x4(positions[j]);
                    outNormals[v + j] = normalMatrix.MultiplyVector(normals[j]).normalized;
                    outUv[v + j] = uv[j];
                }
                for (int j = 0; j < sourceIndices.Length; j += 3)
                {
                    outIndices[t + j] = v + sourceIndices[j];
                    outIndices[t + j + 1] = v + sourceIndices[j + (reflected ? 2 : 1)];
                    outIndices[t + j + 2] = v + sourceIndices[j + (reflected ? 1 : 2)];
                }
            }

            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt16,
                vertices = outPositions, normals = outNormals, uv = outUv, triangles = outIndices };
            mesh.RecalculateBounds();
            if (mesh.subMeshCount != 1 || mesh.vertexCount != outPositions.Length ||
                mesh.GetIndexCount(0) != (uint)(expectedTriangles * 3) ||
                mesh.indexFormat != IndexFormat.UInt16)
                throw new BuildFailedException($"Map dressing cell {name}: expected {expectedTriangles * 3} indices, " +
                    $"got {mesh.GetIndexCount(0)}, {mesh.vertexCount} vertices, {mesh.indexFormat}.");
            return mesh;
        }

        private static void CreateFreeMapDressing()
        {
            var snapshot = JsonUtility.FromJson<DressingLayout>(Require<TextAsset>(DressingSnapshot).text);
            if (snapshot == null || snapshot.sourceSha256 != DressingSourceHash ||
                snapshot.placements == null || snapshot.placements.Length != 60)
                throw new BuildFailedException("Original FreeMapArt placement snapshot is missing or stale.");
            var root = new GameObject("Original boundary and base dressing");
            var palette = CourtMaterial(true);
            var expected = new Dictionary<string, (int Count, int Triangles, Color Tint)>
            {
                ["fern"] = (16, 80, new Color(.65f, .74f, .48f)),
                ["grass_tufts"] = (20, 54, new Color(.65f, .74f, .48f)),
                ["rock_medium"] = (16, 80, new Color(.73f, .69f, .49f)),
                ["lantern_post"] = (4, 142, new Color(.75f, .62f, .42f)),
                ["ruin_wall_low"] = (4, 397, new Color(.73f, .69f, .49f)),
            };
            var groups = snapshot.placements.GroupBy(p => p.asset, StringComparer.Ordinal).ToArray();
            if (groups.Length != expected.Count || groups.Any(g => !expected.ContainsKey(g.Key)))
                throw new BuildFailedException("Unexpected original map dressing asset.");
            int totalTriangles = 0, batches = 0, count = 0;
            foreach (var group in groups)
            {
                var rule = expected[group.Key];
                if (group.Count() != rule.Count)
                    throw new BuildFailedException("Original map dressing count changed: " + group.Key);
                var path = DressingRoot + group.Key + ".glb";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                var prototype = PrefabUtility.InstantiatePrefab(Require<GameObject>(path)) as GameObject;
                if (prototype == null) throw new BuildFailedException("Missing map dressing " + group.Key);
                try
                {
                    // Ignore the Godot-specific collision-only meshes. The scenery
                    // contributes no colliders, shadows from proxies, or brush zones.
                    var real = prototype.GetComponentsInChildren<MeshRenderer>(true)
                        .Where(r => !IsCollisionProxy(r, prototype.transform) &&
                            r.sharedMaterials.Length == 1 && UsesWispmerePalette(r.sharedMaterial)).ToArray();
                    if (real.Length != 1)
                        throw new BuildFailedException("Expected one textured WISPMERE render mesh: " + group.Key);
                    var renderer = real[0];
                    var source = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                    if (source == null || !source.isReadable || source.subMeshCount != 1 ||
                        source.GetTopology(0) != MeshTopology.Triangles ||
                        source.GetIndexCount(0) != (uint)(rule.Triangles * 3))
                        throw new BuildFailedException("Original map dressing mesh changed: " + group.Key);
                    var local = prototype.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                    var material = DressingMaterial(palette, group.Key, rule.Tint);
                    // Small spatial cells retain frustum culling while avoiding one
                    // draw call per fern/grass/rock. The geometry is static and UInt16.
                    foreach (var cell in group.GroupBy(p => (p.x < 0 ? 0 : 1) + (p.z < 0 ? 0 : 2)))
                    {
                        var instances = new List<CombineInstance>();
                        foreach (var p in cell)
                        {
                            if (!(p.x > -17 && p.x < 17 && p.z > -32 && p.z < 32 &&
                                  p.y > -.1f && p.y < .1f && p.scale > .5f && p.scale < 1f) ||
                                float.IsNaN(p.yaw) || float.IsInfinity(p.yaw))
                                throw new BuildFailedException("Invalid original decoration anchor.");
                            var transform = Matrix4x4.TRS(new Vector3(p.x, p.y, p.z),
                                Quaternion.Euler(0, p.yaw, 0), Vector3.one * p.scale);
                            instances.Add(new CombineInstance { mesh = source, subMeshIndex = 0, transform = transform * local });
                        }
                        if (instances.Count * source.vertexCount > 60000)
                            throw new BuildFailedException("Map dressing cell exceeds UInt16 vertex budget.");
                        var merged = AssembleDressingCell(source, instances, group.Key + " cell " + cell.Key,
                            instances.Count * rule.Triangles);
                        string meshPath = Generated + "/MapDressing-" + group.Key + "-" + cell.Key + ".asset";
                        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                        if (existing == null) AssetDatabase.CreateAsset(merged, meshPath);
                        else
                        {
                            EditorUtility.CopySerialized(merged, existing);
                            UnityEngine.Object.DestroyImmediate(merged);
                            merged = existing;
                        }
                        if (merged.GetIndexCount(0) != (uint)(instances.Count * rule.Triangles * 3) ||
                            merged.indexFormat != IndexFormat.UInt16)
                            throw new BuildFailedException("Persisted dressing mesh differs from assembled primitive.");
                        var obj = new GameObject(merged.name);
                        obj.transform.SetParent(root.transform, false);
                        obj.AddComponent<MeshFilter>().sharedMesh = merged;
                        var r = obj.AddComponent<MeshRenderer>();
                        r.sharedMaterial = material;
                        r.receiveShadows = true;
                        r.shadowCastingMode = ShadowCastingMode.On;
                        totalTriangles += instances.Count * rule.Triangles;
                        count += instances.Count;
                        batches++;
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(prototype);
                }
            }
            if (count != 60 || totalTriangles != 5796 || batches > 20 ||
                root.GetComponentsInChildren<Collider>(true).Length != 0)
                throw new BuildFailedException("Original map dressing failed count, topology or collision checks.");
            Debug.Log($"FreeMapArt verified: {count} original placements, {totalTriangles} visible triangles, {batches} UInt16 cells, no colliders.");
        }
    }
}
