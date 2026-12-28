using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private static readonly int[] GromhardMinTriangles = { 20000, 10000, 4000, 1500 };
        private static readonly int[] GromhardMaxTriangles = { 35000, 18000, 8000, 3000 };

        // glTFast does not create Unity LODGroups. All four LODs must be
        // imported together and use the same live animation skeleton.
        private static int HeroLodIndex(Transform node, Transform root)
        {
            for (var current = node; current != null; current = current.parent)
            {
                var name = current.name;
                if (name.Length > 5 && name.StartsWith("LOD", StringComparison.Ordinal)
                    && name[3] >= '0' && name[3] <= '3' && name[4] == '_')
                    return name[3] - '0';
                if (current == root) break;
            }
            return -1;
        }

        // Sample the actual imported Legacy clips, not merely their names.
        // BakeMesh runs CPU skinning in editor even with no camera rendering.
        private static void ValidateGromhardAnimations(GameObject actor, Animation animation,
            IEnumerable<Renderer> allRenderers, HashSet<Transform> skeleton)
        {
            var transforms = actor.GetComponentsInChildren<Transform>(true);
            var restPositions = transforms.Select(t => t.localPosition).ToArray();
            var restRotations = transforms.Select(t => t.localRotation).ToArray();
            var restScales = transforms.Select(t => t.localScale).ToArray();
            var bones = skeleton.ToArray();
            var skins = allRenderers.OfType<SkinnedMeshRenderer>().ToArray();
            try
            {
                foreach (AnimationState state in animation)
                {
                    var clip = state.clip;
                    if (clip == null || clip.length <= 0f || !clip.legacy)
                        throw new BuildFailedException("Invalid imported Gromhard clip.");
                    bool animated = false;
                    Vector3[] firstPositions = null;
                    Quaternion[] firstRotations = null;
                    foreach (var fraction in new[] {0f, .25f, .5f, .75f, 1f})
                    {
                        for (int i = 0; i < transforms.Length; i++)
                        {
                            transforms[i].localPosition = restPositions[i];
                            transforms[i].localRotation = restRotations[i];
                            transforms[i].localScale = restScales[i];
                        }
                        clip.SampleAnimation(animation.gameObject, fraction * clip.length);
                        if (firstPositions == null)
                        {
                            firstPositions = bones.Select(b => b.localPosition).ToArray();
                            firstRotations = bones.Select(b => b.localRotation).ToArray();
                        }
                        else
                        {
                            for (int i = 0; i < bones.Length; ++i)
                                if (Vector3.Distance(bones[i].localPosition, firstPositions[i]) > .0001f ||
                                    Quaternion.Angle(bones[i].localRotation, firstRotations[i]) > .05f)
                                    animated = true;
                        }
                        foreach (var skin in skins)
                        {
                            // Never share a native output buffer across LODs or poses.
                            var source = skin.sharedMesh;
                            if (source == null)
                                throw new BuildFailedException($"Missing {skin.name} mesh at {clip.name} {fraction}");
                            int expected = source.vertexCount;
                            var snapshot = new Mesh();
                            try
                            {
                                skin.BakeMesh(snapshot, false);
                                if (snapshot.vertexCount != expected || expected == 0)
                                    throw new BuildFailedException($"Gromhard {clip.name} {fraction}: invalid baked {skin.name}, " +
                                        $"source={source.name}, expected={expected}, actual={snapshot.vertexCount}, " +
                                        $"bones={skin.bones.Length}, enabled={skin.enabled}, active={skin.gameObject.activeInHierarchy}, readable={source.isReadable}");
                                foreach (var vertex in snapshot.vertices)
                                    if (float.IsNaN(vertex.sqrMagnitude) || float.IsInfinity(vertex.sqrMagnitude) ||
                                        vertex.sqrMagnitude > 36f)
                                        throw new BuildFailedException($"Gromhard {clip.name}: invalid skinned vertex.");
                            }
                            finally { UnityEngine.Object.DestroyImmediate(snapshot); }
                        }
                    }
                    if (!animated) throw new BuildFailedException("Gromhard clip does not move skeleton: " + clip.name);
                    Debug.Log($"GROMHARD_CLIP_SAMPLE_OK {clip.name} {clip.length:F3}s, {skins.Length} skins");
                }
            }
            finally
            {
                for (int i = 0; i < transforms.Length; i++)
                {
                    transforms[i].localPosition = restPositions[i];
                    transforms[i].localRotation = restRotations[i];
                    transforms[i].localScale = restScales[i];
                }
            }
        }


        // Imported skin bounds conservatively include animated poses and are not
        // the physical rest mesh. Measure actual world-space vertices instead.
        private static Bounds GromhardRestGeometry(Renderer renderer)
        {
            if (!(renderer is SkinnedMeshRenderer skin)) return renderer.bounds;
            var snapshot = new Mesh();
            try
            {
                skin.BakeMesh(snapshot, true);
                var points = snapshot.vertices;
                if (points.Length == 0) throw new BuildFailedException("Empty baked rest geometry: " + skin.name);
                var bounds = new Bounds(skin.transform.TransformPoint(points[0]), Vector3.zero);
                foreach (var p in points)
                {
                    var world = skin.transform.TransformPoint(p);
                    if (float.IsNaN(world.sqrMagnitude) || float.IsInfinity(world.sqrMagnitude))
                        throw new BuildFailedException("Non-finite rest vertex: " + skin.name);
                    bounds.Encapsulate(world);
                }
                return bounds;
            }
            finally { UnityEngine.Object.DestroyImmediate(snapshot); }
        }


        // The GLB is the source of the animation clips and bind poses only.
        // Replace all four visual meshes before saving the gameplay prefab.
        private static Mesh BuildGranitMesh(SkinnedMeshRenderer skin, int level)
        {
            var bones = skin.bones;
            var bind = skin.sharedMesh.bindposes;
            var lookup = new Dictionary<string, int>();
            for (int i = 0; i < bones.Length; ++i) lookup.Add(bones[i].name, i);
            var model = new GranitForge(level);
            int count = model.Positions.Count;
            var vertices = new Vector3[count];
            var colors = new Color32[count];
            var weights = new BoneWeight[count];
            for (int i = 0; i < count; ++i)
            {
                var p = model.Positions[i];
                vertices[i] = new Vector3(p.X, p.Y, p.Z);
                uint c = model.Paint[i];
                colors[i] = new Color32((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
                weights[i] = new BoneWeight { boneIndex0 = lookup[model.Joints[i]], weight0 = 1f };
            }
            // The narrowest bevels and links are only a few mm wide. Accumulate
            // area-weighted normals in mm² so they survive vector normalization.
            // Split rings on armour plates still retain their sharp edges.
            var triangles = model.Triangles.ToArray();
            var normals = new Vector3[count];
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                var n = Vector3.Cross((vertices[b] - vertices[a]) * 1000f,
                    (vertices[c] - vertices[a]) * 1000f);
                normals[a] += n;
                normals[b] += n;
                normals[c] += n;
            }
            for (int i = 0; i < count; ++i)
            {
                normals[i].Normalize();
                if (!(normals[i].sqrMagnitude > .99f))
                    throw new BuildFailedException($"Invalid Granit normal on LOD {level}, vertex {i}");
            }
            var mesh = new Mesh { name = "Granit-Jade-LOD" + level };
            mesh.vertices = vertices;
            PaintDepth(vertices, normals, colors, triangles);
            mesh.colors32 = colors;
            mesh.triangles = triangles;
            mesh.bindposes = bind;
            mesh.boneWeights = weights;
            mesh.normals = normals;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static bool SameGranitMesh(Mesh asset, Mesh built)
        {
            return asset != null && asset.isReadable && asset.subMeshCount == 1 &&
                asset.GetTopology(0) == MeshTopology.Triangles &&
                asset.vertexCount == built.vertexCount && asset.GetIndexCount(0) == built.GetIndexCount(0) &&
                asset.vertices.SequenceEqual(built.vertices) && asset.triangles.SequenceEqual(built.triangles) &&
                asset.normals.SequenceEqual(built.normals) && asset.colors32.SequenceEqual(built.colors32) &&
                asset.bindposes.SequenceEqual(built.bindposes) && asset.boneWeights.SequenceEqual(built.boneWeights);
        }

        private static string StageGranitMesh(Mesh built)
        {
            // A warm editor can still have last build's prefab loaded.
            // Leave an identical persistent mesh untouched.
            var path = Generated + "/VanguardMeshes/" + built.name + ".asset";
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (SameGranitMesh(saved, built))
            {
                UnityEngine.Object.DestroyImmediate(built);
                return path;
            }
            return AssetDatabase.GetAssetPath(SaveVanguardMesh(built));
        }

        private static void FitJadeGranit(SkinnedMeshRenderer skin, Mesh mesh, Material dye)
        {
            var bounds = skin.localBounds;
            skin.sharedMesh = null;
            skin.sharedMesh = mesh;
            skin.sharedMaterials = new[] { dye };
            bounds.Expand(.55f);
            skin.localBounds = bounds;
        }

        private static GameObject PrepareGromhardLods(GameObject imported, string sourcePath)
        {
            // Preserve the pre-replacement Granit as a valid visual baseline.
            // The Gromhard source contract independently requires all LOD tags.
            var importedRenderers = imported.GetComponentsInChildren<Renderer>(true);
            if (!importedRenderers.Any(r => HeroLodIndex(r.transform, imported.transform) >= 0))
            {
                using var sha = SHA256.Create();
                var hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(sourcePath))).Replace("-", "");
                if (hash != "D801B51A59C5397F4E236E6D091171766627650569C3772A1DE0B8AAA3B0C3AA")
                    throw new BuildFailedException("New Granit asset is missing Gromhard LOD tags.");
                return imported;
            }

            var actor = PrefabUtility.InstantiatePrefab(imported) as GameObject;
            if (actor == null) throw new BuildFailedException("Could not instantiate Gromhard GLB.");
            try
            {
                PrefabUtility.UnpackPrefabInstance(actor, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                var materialSet = actor.GetComponentsInChildren<Renderer>(true)
                    .SelectMany(r => r.sharedMaterials).Distinct().ToArray();
                if (materialSet.Length != 2)
                    throw new BuildFailedException("Expected two Gromhard PBR atlas materials.");
                foreach (var material in materialSet)
                    foreach (var prop in new[] { "baseColorTexture", "normalTexture", "metallicRoughnessTexture", "occlusionTexture", "emissiveTexture" })
                        if (material == null || !material.HasProperty(prop) || material.GetTexture(prop) == null)
                            throw new BuildFailedException("Missing imported Gromhard PBR texture: " + prop);
                Debug.Log("GROMHARD_PBR_TEXTURES_OK");
                var animations = actor.GetComponentsInChildren<Animation>(true);
                if (animations.Length != 1 || actor.GetComponentsInChildren<LODGroup>(true).Length != 0)
                    throw new BuildFailedException("Gromhard requires one shared Animation and no imported LODGroup.");
                var levels = new List<Renderer>[4];
                for (int i = 0; i < levels.Length; ++i) levels[i] = new List<Renderer>();
                foreach (var renderer in actor.GetComponentsInChildren<Renderer>(true))
                {
                    var level = HeroLodIndex(renderer.transform, actor.transform);
                    if (level < 0)
                        throw new BuildFailedException("Unassigned Gromhard LOD renderer: " + renderer.name);
                    levels[level].Add(renderer);
                }

                var skeleton = new HashSet<Transform>(levels[0].OfType<SkinnedMeshRenderer>()
                    .SelectMany(r => r.bones));
                if (skeleton.Count == 0 || skeleton.Contains(null))
                    throw new BuildFailedException("Missing Gromhard LOD0 bones.");

                var skeletonRoot = skeleton.First();
                while (skeletonRoot != null && skeleton.Any(b => b != skeletonRoot && !b.IsChildOf(skeletonRoot)))
                    skeletonRoot = skeletonRoot.parent;
                if (skeletonRoot == null || skeletonRoot == actor.transform)
                    throw new BuildFailedException("Gromhard lacks a common armature root.");
                Bounds baseline = default;
                var lods = new LOD[4];
                var screens = new[] { .20f, .10f, .04f, 0f };
                for (int i = 0; i < levels.Length; i++)
                {
                    long triangles = 0;
                    Bounds rest = default;
                    var firstBound = true;
                    if (!levels[i].OfType<SkinnedMeshRenderer>().Any())
                        throw new BuildFailedException("Missing skinned Gromhard LOD" + i);
                    foreach (var renderer in levels[i])
                    {
                        Mesh mesh;
                        if (renderer is SkinnedMeshRenderer skin)
                        {
                            if (skin.bones.Length == 0 || skin.bones.Any(b => b == null || !skeleton.Contains(b)))
                                throw new BuildFailedException("Gromhard LOD references a different skeleton: " + skin.name);
                            mesh = skin.sharedMesh;
                            if (mesh == null || mesh.bindposes.Length != skin.bones.Length)
                                throw new BuildFailedException("Gromhard bind pose count mismatch: " + skin.name);
                            if (skin.rootBone == null) skin.rootBone = skeletonRoot;
                            if (skin.rootBone != skeletonRoot && !skin.rootBone.IsChildOf(skeletonRoot))
                                throw new BuildFailedException("Gromhard root bone outside shared skeleton: " + skin.name);
                        }
                        else
                        {
                            if (!skeleton.Any(b => renderer.transform == b || renderer.transform.IsChildOf(b)))
                                throw new BuildFailedException("Unbound Gromhard rigid renderer: " + renderer.name);
                            mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                        }
                        var physicalBounds = GromhardRestGeometry(renderer);
                        if (firstBound) { rest = physicalBounds; firstBound = false; }
                        else rest.Encapsulate(physicalBounds);
                        if (mesh == null) throw new BuildFailedException("Missing Gromhard mesh: " + renderer.name);
                        for (int s = 0; s < mesh.subMeshCount; s++)
                        {
                            if (mesh.GetTopology(s) != MeshTopology.Triangles)
                                throw new BuildFailedException("Gromhard LOD has non-triangle topology.");
                            triangles += mesh.GetIndexCount(s) / 3;
                        }
                    }
                    if (triangles < GromhardMinTriangles[i] || triangles > GromhardMaxTriangles[i])
                        throw new BuildFailedException($"Gromhard LOD{i} triangle budget: {triangles}");
                    if (float.IsNaN(rest.size.sqrMagnitude) || float.IsInfinity(rest.size.sqrMagnitude) ||
                        Mathf.Abs(rest.min.y) > .15f || rest.size.y < 1.60f || rest.size.y > 1.90f)
                        throw new BuildFailedException($"Gromhard LOD{i} invalid ground/height: {rest}");
                    if (i == 0) baseline = rest;
                    else if (Vector3.Distance(rest.min, baseline.min) > .18f ||
                             Vector3.Distance(rest.max, baseline.max) > .18f)
                        throw new BuildFailedException($"Gromhard LOD{i} changes silhouette bounds: {rest}");
                    lods[i] = new LOD(screens[i], levels[i].ToArray());
                    Debug.Log($"Gromhard LOD{i}: {triangles} triangles, {levels[i].Count} renderers, rest bounds {rest}");
                }
                var dye = JadeMaterial("Vanguard");
                var skins = new SkinnedMeshRenderer[levels.Length];
                var paths = new string[levels.Length];
                var counts = new int[levels.Length];
                var indices = new uint[levels.Length];
                // Finish every AssetDatabase write before binding any generated LOD.
                for (int i = 0; i < levels.Length; ++i)
                {
                    if (levels[i].Count != 1 || !(levels[i][0] is SkinnedMeshRenderer skin))
                        throw new BuildFailedException("Expected one skinned Granit renderer per level.");
                    skins[i] = skin;
                    var built = BuildGranitMesh(skin, i);
                    counts[i] = built.vertexCount;
                    indices[i] = built.GetIndexCount(0);
                    paths[i] = StageGranitMesh(built);
                }
                for (int i = 0; i < levels.Length; ++i)
                {
                    var skin = skins[i];
                    var saved = AssetDatabase.LoadAssetAtPath<Mesh>(paths[i]);
                    if (saved == null || !saved.isReadable || saved.vertexCount != counts[i] ||
                        saved.subMeshCount != 1 || saved.GetIndexCount(0) != indices[i] ||
                        saved.boneWeights.Length != counts[i] || !saved.bindposes.SequenceEqual(skin.sharedMesh.bindposes))
                        throw new BuildFailedException($"Granit LOD{i} invalid persisted mesh at {paths[i]}");
                    FitJadeGranit(skin, saved, dye);
                    var rest = GromhardRestGeometry(skin);
                    long triangles = skin.sharedMesh.GetIndexCount(0) / 3;
                    if (triangles < GromhardMinTriangles[i] || triangles > GromhardMaxTriangles[i] ||
                        Mathf.Abs(rest.min.y) > .15f || rest.size.y < 1.60f || rest.size.y > 1.90f)
                        throw new BuildFailedException($"Invalid jade Granit LOD{i}: {triangles} triangles, {rest}");
                    if (i == 0) baseline = rest;
                    else if (Vector3.Distance(rest.min, baseline.min) > .18f ||
                             Vector3.Distance(rest.max, baseline.max) > .18f)
                        throw new BuildFailedException("Inconsistent jade Granit silhouette.");
                    Debug.Log($"GRANIT_JADE_OK LOD{i}: {triangles} triangles, {rest}");
                }
                ValidateGromhardAnimations(actor, animations[0], levels.SelectMany(l => l), skeleton);
                var group = actor.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.None;
                group.SetLODs(lods);
                group.RecalculateBounds();
                if (float.IsNaN(group.size) || float.IsInfinity(group.size) || group.size <= 0f)
                    throw new BuildFailedException("Invalid Gromhard LOD bounds.");

                var prefabPath = Generated + "/GromhardMobile.prefab";
                var result = PrefabUtility.SaveAsPrefabAsset(actor, prefabPath, out var success);
                if (!success || result == null)
                    throw new BuildFailedException("Could not save GromhardMobile prefab.");
                Debug.Log("GROMHARD_LOD_IMPORT_OK");
                return result;
            }
            finally { UnityEngine.Object.DestroyImmediate(actor); }
        }
    }
}
