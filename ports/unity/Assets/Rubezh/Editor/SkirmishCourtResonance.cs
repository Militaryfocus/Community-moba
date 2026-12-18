using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private static void CreateCourtResonance(Transform court)
        {
            const string path = Imported + "ports/unity/Art/Map/Court/guardian_court_resonance.glb";
            const int expectedTriangleCount = 2496;
            const int expectedMaterialCount = 6;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var result = PrefabUtility.InstantiatePrefab(Require<GameObject>(path), court) as GameObject;
            if (result == null) throw new BuildFailedException("Unable to instantiate Court Resonance.");
            result.name = "Guardian Court — Resonance";
            result.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 180f, 0f));
            result.transform.localScale = Vector3.one;
            if (result.GetComponentsInChildren<Collider>(true).Length != 0 ||
                result.GetComponentsInChildren<Collider2D>(true).Length != 0)
                throw new BuildFailedException("Court Resonance must remain decoration-only.");

            var shader = Require<Shader>("Assets/Rubezh/Art/CourtStone.shader");
            if (!shader.isSupported) throw new BuildFailedException("Court stone shader is not supported.");
            var assigned = new HashSet<Material>();
            var renderers = result.GetComponentsInChildren<MeshRenderer>(true);
            uint triangles = 0;
            foreach (var renderer in renderers)
            {
                var bounds = renderer.bounds;
                var center = court.position;
                if (bounds.min.x < center.x - 6.42f || bounds.max.x > center.x + 6.42f ||
                    bounds.min.z < center.z - 6.42f || bounds.max.z > center.z + 6.42f ||
                    bounds.min.y < center.y - .02f || bounds.max.y > center.y + .58f)
                    throw new BuildFailedException("Court Resonance sits outside authored ground bounds.");
                if (!renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null)
                    throw new BuildFailedException("A Court Resonance mesh is missing.");
                var mesh = filter.sharedMesh;
                var slots = renderer.sharedMaterials;
                if (slots.Length != mesh.subMeshCount)
                    throw new BuildFailedException("Court Resonance mesh and material counts disagree.");
                for (int slot = 0; slot < slots.Length; slot++)
                {
                    if (mesh.GetTopology(slot) != MeshTopology.Triangles || mesh.GetIndexCount(slot) % 3u != 0)
                        throw new BuildFailedException("Court Resonance called for triangular meshes.");
                    triangles += mesh.GetIndexCount(slot) / 3u;
                    if (slots[slot] == null) throw new BuildFailedException("Missing original Court Resonance material.");
                    slots[slot] = ResonanceMaterial(shader, slots[slot].name);
                    assigned.Add(slots[slot]);
                }
                renderer.sharedMaterials = slots;
                renderer.receiveShadows = true;
                renderer.shadowCastingMode = ShadowCastingMode.On;
            }
            if (renderers.Length != expectedMaterialCount || assigned.Count != expectedMaterialCount ||
                triangles != expectedTriangleCount)
                throw new BuildFailedException($"Unexpected Court Resonance: {renderers.Length} meshes, {assigned.Count} materials, {triangles} triangles.");
            Debug.Log($"Court Resonance verified: {triangles} decorative triangles, {assigned.Count} explicit materials, no colliders.");
        }

        private static Material ResonanceMaterial(Shader shader, string name)
        {
            // Mirror the linear color factors of the original Blender GLB.
            // Use a known Built-in shader rather than relying on per-platform glTFast material fallback.
            (string suffix, Color color, float roughness, float metal, Vector3 glow) = name switch
            {
                var n when n.Contains("Glacial sandstone", StringComparison.Ordinal) =>
                    ("Sandstone", new Color(.21f, .295f, .307f), .72f, 0f, Vector3.zero),
                var n when n.Contains("Aged bronze", StringComparison.Ordinal) =>
                    ("Bronze", new Color(.29f, .171f, .085f), .62f, .58f, Vector3.zero),
                var n when n.Contains("Sealed runes", StringComparison.Ordinal) =>
                    ("Runes", new Color(.035f, .35f, .40f), .47f, .20f, new Vector3(.01925f, .1925f, .22f)),
                var n when n.Contains("Lichen grey", StringComparison.Ordinal) =>
                    ("Lichen", new Color(.12f, .226f, .204f), .94f, 0f, Vector3.zero),
                var n when n.Contains("Tempest basalt", StringComparison.Ordinal) =>
                    ("Basalt", new Color(.073f, .11f, .125f), .84f, 0f, Vector3.zero),
                var n when n.Contains("Echo fragments", StringComparison.Ordinal) =>
                    ("Echo", new Color(.038f, .34f, .39f), .37f, .15f, new Vector3(.0323f, .289f, .3315f)),
                _ => throw new BuildFailedException("Unrecognized Court Resonance material: " + name)
            };
            var path = Generated + "/CourtResonance-" + suffix + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else material.shader = shader;
            material.SetFloat("_UsePalette", 0f);
            material.SetVector("_PlainColor", new Vector4(color.r, color.g, color.b, 1));
            material.SetFloat("_PlainSmoothness", 1f - roughness);
            material.SetFloat("_PlainMetallic", metal);
            // Reduce additive highlights versus Blender so art does not read as a hit warning.
            material.SetVector("_PlainEmissive", new Vector4(glow.x, glow.y, glow.z, 0) * .52f);
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }
    }
}
