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
        private enum Finish { Stone, Soil, Grass, Leaf, Wood, Water, Inlay, Basalt }
        private static readonly string[] SurfaceNames = { "sandstone", "loam", "meadow", "canopy", "oak", "current", "inlay", "basalt" };
        // Projection and finish thresholds are ported from MapWorld._uv and MapWorld._finish.
        private static readonly float[] SurfaceRepeat = { .39f, .41f, .43f, .63f, .82f, .25f, .40f, .59f };

        private static Texture2D RequireMapTexture(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new BuildFailedException("Original map texture did not import: " + path);
            if (!importer.mipmapEnabled || importer.wrapMode != TextureWrapMode.Repeat ||
                importer.filterMode != FilterMode.Trilinear || importer.textureCompression != TextureImporterCompression.Uncompressed)
            {
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            return Require<Texture2D>(path);
        }

        private const string PbrFolder = Imported + "ports/unity/Art/Map/PBR/";
        private const string LaneAlbedo = Imported + "ports/unity/Art/Map/lane_base.png";

        // Import normal and packed ORM maps as data, not sRGB color. Retain the
        // original 1K resolution in the QA build; mobile compression needs device QA.
        private static Texture2D RequirePbrTexture(string path, bool normal, bool color, int size = 1024, bool alphaCutout = false)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new BuildFailedException("PBR texture did not import: " + path);
            var expected = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != expected || importer.sRGBTexture != color ||
                importer.convertToNormalmap || !importer.mipmapEnabled ||
                importer.wrapMode != TextureWrapMode.Repeat || importer.filterMode != FilterMode.Trilinear ||
                importer.textureCompression != TextureImporterCompression.Uncompressed ||
                importer.maxTextureSize != size || importer.npotScale != TextureImporterNPOTScale.None ||
                (alphaCutout && (!importer.alphaIsTransparency || !importer.mipMapsPreserveCoverage)))
            {
                importer.textureType = expected;
                importer.sRGBTexture = color;
                importer.convertToNormalmap = false;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.maxTextureSize = size;
                if(alphaCutout){importer.alphaIsTransparency=true;importer.mipMapsPreserveCoverage=true;importer.alphaTestReferenceValue=.44f;}
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.SaveAndReimport();
            }
            var texture = Require<Texture2D>(path);
            if (texture.width != size || texture.height != size)
                throw new BuildFailedException("PBR source resolution changed: " + path);
            return texture;
        }

        private static string PbrSet(Finish finish)
        {
            switch (finish)
            {
                case Finish.Stone: return "pavers";
                case Finish.Soil: return "lane";
                case Finish.Grass: return "forest";
                case Finish.Wood: return "wood";
                case Finish.Basalt: return "moss";
                default: return null; // foliage, water and inlay use their own renderer
            }
        }

        private static Material NewTerrainPbr(string name, string set, Texture original,
            float cull, float smooth, float blend, float strength, string sourceFolder = null, int detailMapSize = 1024)
        {
            var shader = Require<Shader>("Assets/Rubezh/Art/MapTerrainPbr.shader");
            if (!shader.isSupported) throw new BuildFailedException("Terrain PBR shader is not supported.");
            var path = Generated + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else mat.shader = shader;
            var folder=sourceFolder??PbrFolder;
            var albedo = sourceFolder==null&&set == "lane" ? LaneAlbedo : folder + set + "_base.png";
            mat.SetTexture("_MainTex", original);
            mat.SetTexture("_DetailAlbedo", RequirePbrTexture(albedo, false, true));
            mat.SetTexture("_NormalMap", RequirePbrTexture(folder + set + "_normal.png", true, false,detailMapSize));
            mat.SetTexture("_ORM", RequirePbrTexture(folder + set + "_orm.png", false, false,detailMapSize));
            mat.SetFloat("_Cull", cull);
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_DetailBlend", blend);
            mat.SetFloat("_NormalStrength", strength);
            mat.SetFloat("_AOStrength", .45f);
            mat.enableInstancing = false;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material[] TerrainMaterials(Material paint)
        {
            var result = new Material[SurfaceNames.Length];
            for (var i = 0; i < result.Length; i++)
            {
                var finish = (Finish)i;
                var webp = finish == Finish.Stone || finish == Finish.Grass || finish == Finish.Leaf || finish == Finish.Basalt;
                var folder = webp ? "ports/unity/Art/Map/" : "prototypes/ratibor_sandbox/assets/rubezh_textures/";
                var texture = RequireMapTexture(Imported + folder + SurfaceNames[i] + ".png");
                var smooth = finish == Finish.Water ? .46f : finish == Finish.Inlay ? .35f : .09f;
                var set = PbrSet(finish);
                var name = "Surface-" + SurfaceNames[i];
                var mat = finish == Finish.Water ? NewRiverMaterial(name, texture)
                    : set != null ? NewTerrainPbr(name, set, texture, 2, smooth, .65f, .5f)
                    : NewMapMaterial(paint, name, texture, 0, 2.8f, 2, smooth);
                // Terrain chunks are distinct meshes. On GLES the instanced path can hide these surfaces.
                // Keep batching on repeated scenery; render each authored terrain chunk normally.
                mat.enableInstancing = false;
                if (set == null && finish != Finish.Water)
                {
                    mat.shader = paint.shader;
                    mat.SetFloat("_Flow", 0f);
                    mat.SetFloat("_Glow", finish == Finish.Inlay ? .22f : 0f);
                }
                EditorUtility.SetDirty(mat);
                result[i] = mat;
            }
            return result;
        }

        private static Finish TerrainFinish(Vector3 p, Vector3 n, Color c)
        {
            var value = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            var minimum = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            var saturation = value > 0f ? (value - minimum) / value : 0;
            if (value > .50f && saturation > .21f &&
                ((c.b > c.r * 1.36f && c.b > .45f) ||
                 (c.g > c.r * 1.32f && c.g > .52f) ||
                 (c.r > c.g * 2.45f && c.r > .68f))) return Finish.Inlay;
            if (Mathf.Abs(p.x) > 16.8f && Mathf.Abs(p.x) < 22f &&
                p.y > -.10f && p.y < -.018f && c.b > c.r * 1.11f && c.g > c.r * 1.05f) return Finish.Water;
            if (p.y < -.10f) return Finish.Grass;
            if (saturation < .42f && value < .33f && p.y > .19f) return Finish.Basalt;
            if (c.g > c.r * 1.21f && c.g > c.b * 1.49f) return Finish.Leaf;
            if (c.r > c.g * 1.4f && c.b < c.g * .73f && p.y > .22f) return Finish.Wood;
            return p.y < -.044f && Mathf.Abs(p.x) < 4.4f && n.y > .8f ? Finish.Soil : Finish.Stone;
        }

        private static Vector2 TerrainUV(Vector3 p, Vector3 n, Finish finish)
        {
            // The authored map projects texture in the Godot frame (Z is opposite the simulation).
            p.z = -p.z;
            var scale = SurfaceRepeat[(int)finish];
            Vector2 uv;
            if (finish == Finish.Wood && Mathf.Abs(n.y) < .8f) uv = new Vector2(p.x + p.z, p.y * .22f);
            else if (Mathf.Abs(n.y) > .63f) uv = new Vector2(p.x, p.z);
            else if (Mathf.Abs(n.x) > Mathf.Abs(n.z)) uv = new Vector2(p.z, -p.y);
            else uv = new Vector2(p.x, -p.y);
            return new Vector2(uv.x * scale, 1f - uv.y * scale);
        }

        // The material/UV pass expands one vertex per triangle corner. Keep each
        // generated index buffer well inside UInt16 without touching the authored topology.
        private const int TerrainChunkVertices = 60000; // Divisible by 3: never split a triangle.

        private static void ApplyTerrainFinishes(GameObject ground, Material paint)
        {
            var mats = TerrainMaterials(paint);
            int total = 0, water = 0, chunks = 0;
            foreach (var filter in ground.GetComponentsInChildren<MeshFilter>(true))
            {
                var original = filter.sharedMesh;
                var source = original.vertices;
                var sourceNormals = original.normals;
                var color = original.colors;
                var order = original.triangles;
                if (order.Length == 0 || order.Length % 3 != 0 ||
                    sourceNormals.Length != source.Length || color.Length != source.Length)
                    throw new BuildFailedException("Original terrain lacks triangles, normals or vertex paint.");
                var originalRenderer = filter.GetComponent<MeshRenderer>();
                var xf = filter.transform.localToWorldMatrix;
                for (int first = 0; first < order.Length; first += TerrainChunkVertices)
                {
                    int count = Math.Min(TerrainChunkVertices, order.Length - first);
                    var points = new Vector3[count];
                    var colors = new Color[count];
                    var normals = new Vector3[count];
                    var uv = new Vector2[count];
                    var buckets = new List<int>[mats.Length];
                    for (var i = 0; i < mats.Length; i++) buckets[i] = new List<int>();
                    for (int local = 0; local < count; local += 3)
                    {
                        int i = first + local;
                        var a = xf.MultiplyPoint3x4(source[order[i]]);
                        var b = xf.MultiplyPoint3x4(source[order[i+1]]);
                        var c = xf.MultiplyPoint3x4(source[order[i+2]]);
                        // Keep the source normals, winding, paint and authored world-space UVs.
                        var faceNormal = xf.MultiplyVector(sourceNormals[order[i]]).normalized;
                        var finish = TerrainFinish((a+b+c) / 3f, faceNormal, color[order[i]]);
                        for (int j = 0; j < 3; j++)
                        {
                            int idx = local + j;
                            int sourceIndex = order[i + j];
                            points[idx] = source[sourceIndex];
                            normals[idx] = sourceNormals[sourceIndex];
                            colors[idx] = color[sourceIndex];
                            uv[idx] = TerrainUV(j == 0 ? a : j == 1 ? b : c, faceNormal, finish);
                            buckets[(int)finish].Add(idx);
                        }
                    }

                    int reconstructed = 0;
                    var mesh = new Mesh { name = "Textured original terrain", indexFormat = IndexFormat.UInt16,
                        vertices = points, colors = colors, normals = normals, uv = uv, subMeshCount = mats.Length };
                    for (var i = 0; i < mats.Length; i++)
                    {
                        mesh.SetTriangles(buckets[i], i, false);
                        reconstructed += buckets[i].Count;
                    }
                    if (reconstructed != count || mesh.vertexCount != count || mesh.indexFormat != IndexFormat.UInt16)
                        throw new BuildFailedException("Terrain chunk changed its triangle data or exceeded UInt16.");
                    total += reconstructed / 3;
                    water += buckets[(int)Finish.Water].Count / 3;
                    mesh.RecalculateTangents(); // same vertices/triangles; tangent basis for the normal maps
                    if (mesh.tangents.Length != count)
                        throw new BuildFailedException("Missing terrain tangents for the PBR pass.");
                    mesh.RecalculateBounds();
                    var path = Generated + $"/OriginalTerrainChunk{chunks++:00}.asset";
                    var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                    if (existing == null) AssetDatabase.CreateAsset(mesh, path);
                    else
                    {
                        EditorUtility.CopySerialized(mesh, existing);
                        UnityEngine.Object.DestroyImmediate(mesh);
                        mesh = existing;
                    }

                    if (first == 0)
                    {
                        filter.sharedMesh = mesh;
                        originalRenderer.sharedMaterials = mats;
                    }
                    else
                    {
                        var child = new GameObject($"Terrain chunk {chunks:00}") { layer = filter.gameObject.layer };
                        child.transform.SetParent(filter.transform, false);
                        child.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var renderer = child.AddComponent<MeshRenderer>();
                        renderer.sharedMaterials = mats;
                        renderer.receiveShadows = originalRenderer.receiveShadows;
                        renderer.shadowCastingMode = originalRenderer.shadowCastingMode;
                        renderer.lightProbeUsage = originalRenderer.lightProbeUsage;
                        renderer.reflectionProbeUsage = originalRenderer.reflectionProbeUsage;
                        renderer.enabled = originalRenderer.enabled;
                    }
                }
            }
            if (total != 62598 || water == 0 || chunks < 2)
                throw new BuildFailedException($"Unexpected original terrain: {total} triangles, {water} river triangles, {chunks} chunks.");
            Debug.Log($"Textured terrain verified: {total} original triangles; {water} river triangles; {chunks} UInt16 chunks.");
        }

        private static void CreateGuardianCourt(float[] center, Material paint, float scale = 1f)
        {
            const string props = Imported + "prototypes/ratibor_sandbox/assets/free_map_art/";
            var palette = CourtMaterial(true);
            var plain = CourtMaterial(false);
            var root = new GameObject("Guardian Court");
            root.transform.position = new Vector3(center[0], 0, center[1]);
            CreateCourtResonance(root.transform);
            // Original ruin anchors were authored in the Godot map frame. Keep the 180° battle symmetry
            // and existing movement geometry. These scenery props do not add a Collider.
            for (int side = -1; side <= 1; side += 2)
            {
                PlaceCourtProp(root.transform, props, "ruin_arch_broken",
                    new Vector3(6.7f * side, .02f, -4.1f * side), .52f + Mathf.PI * side, .68f, palette, plain);
                PlaceCourtProp(root.transform, props, "ruin_column_broken",
                    new Vector3(-6.2f * side, .04f, -4.9f * side), .42f * side, .78f, palette, plain);
                // Move the existing obelisk model to the clearing edge, outside the central platform.
                PlaceCourtProp(root.transform, props, "ruin_obelisk_rune",
                    new Vector3(5.35f * side, .045f, 4.85f * side), .4f * side, .71f, palette, plain);
            }

            // Hand-authored inlay strokes, low emission so they cannot be confused with damage warnings.
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var colors = new List<Color>();
            void Stroke(Vector2 a, Vector2 b, float width, Color color)
            {
                var d = (b-a).normalized;
                var side = new Vector2(-d.y, d.x) * (width * .5f);
                var index = vertices.Count;
                foreach (var p in new[] {a-side, a+side, b+side, b-side})
                {
                    vertices.Add(new Vector3(p.x, .052f, p.y));
                    colors.Add(color);
                }
                indices.AddRange(new[] {index, index+1, index+2, index, index+2, index+3});
            }
            var tint = new Color(.32f, .68f, .53f);
            const int marks = 16;
            for (var i = 0; i < marks; i++)
            {
                var angle = i * (2f * Mathf.PI / marks);
                var radial = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
                var tangent = new Vector2(radial.y, -radial.x);
                var p = radial * 3.2f;
                Stroke(p - radial * .19f, p + radial * .19f, .036f, tint);
                Stroke(p, p + radial * .13f + tangent * .14f, .028f, tint);
                Stroke(p, p - radial * .13f - tangent * .14f, .028f, tint);
            }
            var mesh = new Mesh {name = "Guardian's carved inlay", vertices = vertices.ToArray(), colors = colors.ToArray(),
                triangles = indices.ToArray(), uv = new Vector2[vertices.Count]};
            var normals = new Vector3[vertices.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            mesh.normals = normals;
            mesh.RecalculateBounds();
            var meshPath = Generated + "/GuardianCourtInlay.asset";
            var previous = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (previous == null) AssetDatabase.CreateAsset(mesh, meshPath);
            else
            {
                EditorUtility.CopySerialized(mesh, previous);
                UnityEngine.Object.DestroyImmediate(mesh);
                mesh = previous;
            }
            var layer = new GameObject("Muted rune inlay");
            layer.transform.SetParent(root.transform, false);
            layer.AddComponent<MeshFilter>().sharedMesh = mesh;
            var material = NewMapMaterial(paint, "GuardianCourtInlay", null, 0, 2.8f, 0, .13f);
            material.SetFloat("_Glow", .36f);
            EditorUtility.SetDirty(material);
            var renderer = layer.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.receiveShadows = true;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            root.transform.localScale = Vector3.one * scale;
        }

        private static Material CourtMaterial(bool textured)
        {
            var shader = Require<Shader>("Assets/Rubezh/Art/CourtStone.shader");
            if (!shader.isSupported) throw new BuildFailedException("Court stone shader is not supported.");
            string path = Generated + (textured ? "/CourtPalette.mat" : "/CourtDefault.mat");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else mat.shader = shader;
            if (textured)
            {
                const string art = Imported + "ports/unity/Art/Map/Court/";
                var ormImporter = AssetImporter.GetAtPath(art + "ORM.png") as TextureImporter;
                if (ormImporter == null) throw new BuildFailedException("Court roughness map did not import.");
                if (ormImporter.sRGBTexture) { ormImporter.sRGBTexture = false; ormImporter.SaveAndReimport(); }
                mat.SetTexture("_MainTex", RequireMapTexture(art + "Albedo.png"));
                mat.SetTexture("_ORM", RequireMapTexture(art + "ORM.png"));
                mat.SetTexture("_EmissionMap", RequireMapTexture(art + "Emission.png"));
                mat.SetFloat("_UsePalette", 1f);
                mat.SetColor("_PaletteTint", Color.white);
                mat.SetFloat("_PaletteEmission", .45f);
            }
            else mat.SetFloat("_UsePalette", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void PlaceCourtProp(Transform parent, string folder, string id, Vector3 pos, float yawInGodot, float scale, Material palette, Material plain)
        {
            var path = folder + id + ".glb";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var obj = PrefabUtility.InstantiatePrefab(Require<GameObject>(path), parent) as GameObject;
            if (obj == null) throw new BuildFailedException("Guardian Court art missing: " + id);
            obj.transform.SetLocalPositionAndRotation(pos, Quaternion.Euler(0, 180f - yawInGodot * Mathf.Rad2Deg, 0));
            obj.transform.localScale = Vector3.one * scale;
            var renderers = obj.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) throw new BuildFailedException("Guardian Court renderer missing: " + id);
            int texturedSlots = 0;
            foreach (var r in renderers)
            {
                // glTFast does not have to interpret Godot's -convcolonly suffix;
                // do not let an untextured proxy box obscure the original ruin.
                if (IsCollisionProxy(r, obj.transform))
                {
                    r.enabled = false;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    continue;
                }
                var materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    bool textured = source != null && source.name.Contains("Wispmere_Palette");
                    materials[i] = textured ? palette : plain;
                    if (textured) texturedSlots++;
                }
                r.sharedMaterials = materials;
                r.receiveShadows = true;
                r.shadowCastingMode = ShadowCastingMode.On;
            }
            if (texturedSlots == 0) throw new BuildFailedException("Court palette was not assigned: " + id);
            Debug.Log($"Court material verified: {id}, {texturedSlots} textured slots with explicit shader.");
            foreach (var collider in obj.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        }
    }
}
