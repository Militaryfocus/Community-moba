using System;
using System.Collections.Generic;
using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    // Original, procedural decorative geometry. No collider, obstacle, gameplay
    // radius, scene layer or simulation input is created or changed by this pass.
    public static partial class SkirmishApk
    {
        private sealed class LandscapeMesh
        {
            public readonly List<Vector3> Points = new List<Vector3>();
            public readonly List<Color> Colors = new List<Color>();
            public readonly List<Vector2> UV = new List<Vector2>();
            public readonly List<int> Triangles = new List<int>();

            public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
            {
                int i = Points.Count;
                Points.Add(a); Points.Add(b); Points.Add(c);
                Colors.Add(ca); Colors.Add(cb); Colors.Add(cc);
                UV.Add(new Vector2(a.x, a.z)); UV.Add(new Vector2(b.x, b.z)); UV.Add(new Vector2(c.x, c.z));
                Triangles.Add(i); Triangles.Add(i + 1); Triangles.Add(i + 2);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color low, Color high)
            {
                Triangle(a, b, c, low, low, high);
                Triangle(a, c, d, low, high, high);
            }

            public Mesh Build(string name)
            {
                if (Points.Count == 0 || Points.Count > 60000 ||
                    Points.Count != Triangles.Count || Colors.Count != Points.Count)
                    throw new BuildFailedException("Invalid landscape cell: " + name);
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt16 };
                mesh.SetVertices(Points);
                mesh.SetColors(Colors);
                mesh.SetUVs(0, UV);
                mesh.SetTriangles(Triangles, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                if (mesh.GetIndexCount(0) != (uint)Triangles.Count || mesh.indexFormat != IndexFormat.UInt16)
                    throw new BuildFailedException("Landscape geometry was truncated: " + name);
                return mesh;
            }
        }

        private static float Unit(System.Random rng) => (float)rng.NextDouble();
        private static Vector3 Polar(Vector3 center, float radius, float angle, float height) =>
            center + new Vector3(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);

        // A folded, tapering leaf has a central ridge and two curved segments.
        // Two-sided material avoids alpha cards and their mobile overdraw.
        private static void Leaf(LandscapeMesh m, Vector3 root, float angle, float length,
            float width, float height, Color dark, Color light)
        {
            var dir = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var right = new Vector3(-dir.z, 0, dir.x) * width;
            var middle = root + dir * (length * .43f) + Vector3.up * (height * .78f);
            var ridge = middle + Vector3.up * (width * .20f);
            var tip = root + dir * length + Vector3.up * height;
            m.Triangle(root, ridge, middle + right, dark, light, dark);
            m.Triangle(root, middle - right, ridge, dark, dark, light);
            m.Triangle(ridge, tip, middle + right, light, light, dark);
            m.Triangle(ridge, middle - right, tip, light, dark, light);
        }

        // Restrict all additional brush blades to the authored stealth ellipse.
        // Their maximum horizontal reach is included in the conservative .62 radius.
        private static void BrushDetail(LandscapeMesh m, SkirmishView.BrushZone brush, int index, float floor = .018f)
        {
            if (brush.pos.Length != 2 || brush.radii.Length != 2 ||
                brush.radii[0] <= 0f || brush.radii[1] <= 0f)
                throw new BuildFailedException("Invalid brush zone.");
            var rng = new System.Random(18831 + index * 97);
            float reach = Mathf.Min(brush.radii[0], brush.radii[1]) * .29f;
            for (int j = 0; j < 20; j++)
            {
                float a = Unit(rng) * Mathf.PI * 2f, r = Mathf.Sqrt(Unit(rng)) * .62f;
                var origin = new Vector3(brush.pos[0] + Mathf.Cos(a) * brush.radii[0] * r,
                    floor, brush.pos[1] + Mathf.Sin(a) * brush.radii[1] * r);
                float hue = Unit(rng);
                var dark = Color.Lerp(new Color(.108f, .22f, .12f), new Color(.20f, .31f, .13f), hue);
                var light = Color.Lerp(new Color(.32f, .54f, .19f), new Color(.51f, .65f, .28f), hue);
                for (int k = 0; k < 3; k++)
                    Leaf(m, origin, a + k * 2.0944f, reach * (.64f + .36f * Unit(rng)),
                        reach * .12f, .30f + Unit(rng) * .32f, dark, light);
            }
        }

        // Weathered multi-faceted basalt stack outside playable ground. Every
        // point is outside the combat bounds, rather than a false path blocker.
        private static void Rock(LandscapeMesh m, Vector3 center, float width, float height, int seed)
        {
            var rng = new System.Random(seed);
            const int sides = 7;
            var bottom = new Vector3[sides];
            var middle = new Vector3[sides];
            var top = new Vector3[sides];
            float phase = Unit(rng) * Mathf.PI;
            for (int i = 0; i < sides; i++)
            {
                float a = phase + 2 * Mathf.PI * i / sides;
                float r = width * (.72f + Unit(rng) * .27f);
                bottom[i] = Polar(center, r, a, -.12f);
                middle[i] = Polar(center, r * (.90f + .12f * Unit(rng)), a + .09f, height * .38f);
                top[i] = Polar(center, r * (.42f + .13f * Unit(rng)), a - .16f,
                    height * (.76f + .16f * Unit(rng)));
            }
            Color baseStone = new Color(.21f, .25f, .24f);
            Color weathered = new Color(.34f, .39f, .35f);
            Color moss = new Color(.40f, .46f, .29f);
            var peak = center + Vector3.up * height;
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                var facet = Color.Lerp(weathered, moss, Unit(rng) * .62f);
                m.Quad(bottom[j], bottom[i], middle[i], middle[j], baseStone, facet);
                m.Quad(middle[j], middle[i], top[i], top[j], facet, moss);
                m.Triangle(top[j], top[i], peak, facet, facet, moss);
            }
        }

        // Broken inlaid stone border, low-profile and clearly different from
        // targeting/reveal indicators. Existing tower/base/camp art stays intact.
        private static void Inlay(LandscapeMesh m, Vector3 center, float radius,
            float thickness, Color trim, int segments)
        {
            Color edge = new Color(.30f, .32f, .29f);
            for (int j = 0; j < segments; j++)
            {
                if (j % 4 == 3) continue; // interruptions are deliberate, not range indicators.
                float a = 2 * Mathf.PI * (j + .08f) / segments;
                float b = 2 * Mathf.PI * (j + .92f) / segments;
                var p0 = Polar(center, radius, a, .015f);
                var p1 = Polar(center, radius, b, .015f);
                var q0 = Polar(center, radius + thickness, a, .026f);
                var q1 = Polar(center, radius + thickness, b, .026f);
                m.Quad(p0, p1, q1, q0, trim, edge);
            }
        }

        private static void PersistLandscapeCell(GameObject parent, string name, LandscapeMesh data,
            Material material, bool castShadows)
        {
            var mesh = data.Build(name);
            var path = Generated + "/Polish-" + name + ".asset";
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved == null) AssetDatabase.CreateAsset(mesh, path);
            else
            {
                EditorUtility.CopySerialized(mesh, saved);
                UnityEngine.Object.DestroyImmediate(mesh);
                mesh = saved;
            }
            if (mesh.GetIndexCount(0) != (uint)data.Triangles.Count)
                throw new BuildFailedException("Persisted landscape cell mismatch: " + name);
            var obj = new GameObject(name);
            obj.transform.SetParent(parent.transform, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.receiveShadows = true;
            renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            if (obj.GetComponent<Collider>() != null)
                throw new BuildFailedException("Decoration must be render-only.");
        }

        private static void PolishLandscape(SkirmishView.Map map, Material paint)
        {
            var root = new GameObject("Original landscape polish (render only)");
            var leaf = NewMapMaterial(paint, "PolishFoliage", null, .055f, .75f, 0f, .06f);
            var stone = NewMapMaterial(paint, "PolishBasalt", null, 0f, 1f, 0f, .10f);
            var trim = NewMapMaterial(paint, "PolishMasonry", null, 0f, 1f, 0f, .14f);
            // The new geometry is already batched spatially; no instanced matrix
            // array or additional real-time lights are needed.
            leaf.enableInstancing = stone.enableInstancing = trim.enableInstancing = false;
            EditorUtility.SetDirty(leaf); EditorUtility.SetDirty(stone); EditorUtility.SetDirty(trim);
            var brushCells = new LandscapeMesh[4];
            var rockCells = new LandscapeMesh[4];
            var trimCells = new LandscapeMesh[4];
            for (int i = 0; i < 4; i++)
            { brushCells[i] = new LandscapeMesh(); rockCells[i] = new LandscapeMesh(); trimCells[i] = new LandscapeMesh(); }
            int Cell(float x, float z) => (x < 0 ? 0 : 1) + (z < 0 ? 0 : 2);
            for (int i = 0; i < map.brushes.Length; i++)
            {
                var b = map.brushes[i];
                BrushDetail(brushCells[Cell(b.pos[0], b.pos[1])], b, i);
            }
            var forest = JsonUtility.FromJson<Woodland>(Require<TextAsset>(Imported + "ports/unity/Art/Map/woodland.json").text);
            int crowns = 0;
            foreach (var batch in forest.batches)
            {
                if (!batch.asset.EndsWith("_near_leaf", StringComparison.Ordinal)) continue;
                for (int k = 0; k < batch.matrices.Length; k += 7)
                {
                    var x = batch.matrices;
                    var rng = new System.Random(81273 + crowns * 41);
                    var cell = brushCells[Cell(x[k], x[k+2])];
                    var amber = batch.asset.StartsWith("amber_", StringComparison.Ordinal);
                    var pine = batch.asset.StartsWith("pine_", StringComparison.Ordinal);
                    var dark = amber ? new Color(.36f,.25f,.10f) : new Color(.14f,.29f,.15f);
                    var light = amber ? new Color(.68f,.47f,.17f) : new Color(.35f,.57f,.24f);
                    float scale = x[k+4];
                    for (int j = 0; j < 8; j++)
                    {
                        float a = j * Mathf.PI * .25f + Unit(rng) * .32f;
                        float r = (pine ? .48f : .89f) * scale;
                        var at = new Vector3(x[k] + Mathf.Cos(a)*r,
                            x[k+1] + (2.43f + Unit(rng)*.65f)*scale,
                            x[k+2] + Mathf.Sin(a)*r);
                        Leaf(cell, at, a, .31f*scale, .095f*scale, .17f*scale, dark, light);
                    }
                    crowns++;
                }
            }
            if (crowns != 35) throw new BuildFailedException("Original near woodland placement count changed.");
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 12; i++)
                {
                    float z = -30.8f + i * 5.6f;
                    float x = side * (map.half_width + 5.2f + .35f * Mathf.Sin(i * 1.7f));
                    var cell = rockCells[Cell(x, z)];
                    Rock(cell, new Vector3(x, -.035f, z), .96f, 1.1f + .58f * Mathf.Abs(Mathf.Sin(i)), 4721 + i * 53 + side);
                    Rock(cell, new Vector3(x + side * .72f, -.035f, z + .66f), .55f, .72f, 8243 + i * 23 + side);
                }
            foreach (var t in map.towers)
            {
                var color = t.team == 0 ? new Color(.38f, .54f, .58f) : new Color(.62f, .39f, .32f);
                Inlay(trimCells[Cell(t.pos[0], t.pos[1])], new Vector3(t.pos[0], .025f, t.pos[1]), t.radius + .035f, .14f, color, 12);
            }
            foreach (var camp in map.stones)
            {
                var color = camp.kind == "heal" ? new Color(.42f, .52f, .31f) : new Color(.32f, .50f, .57f);
                // Follow the original visual plinth, not the larger camp combat range.
                Inlay(trimCells[Cell(camp.pos[0], camp.pos[1])], new Vector3(camp.pos[0], .02f, camp.pos[1]), camp.radius + .16f, .11f, color, 12);
            }
            for (int side = -1; side <= 1; side += 2)
                Inlay(trimCells[Cell(side * map.core_x, side * map.core_z)], new Vector3(side * map.core_x, .025f, side * map.core_z),
                    map.core_radius + .83f, .14f, side < 0 ? new Color(.38f, .54f, .58f) : new Color(.62f, .39f, .32f), 16);

            int triangles = 0;
            for (int i = 0; i < 4; i++)
            {
                PersistLandscapeCell(root, "Brush-" + i, brushCells[i], leaf, false);
                PersistLandscapeCell(root, "Cliff-" + i, rockCells[i], stone, false);
                PersistLandscapeCell(root, "Masonry-" + i, trimCells[i], trim, false);
                triangles += (brushCells[i].Triangles.Count + rockCells[i].Triangles.Count + trimCells[i].Triangles.Count) / 3;
            }
            // 16*20*3*4 brush tris, 35*8*4 canopy tris, 48*35 rock tris, plus masonry.
            if (root.transform.childCount != 12 || triangles != 6868)
                throw new BuildFailedException("Landscape detail budget changed: " + triangles);
            Debug.Log($"LANDSCAPE_POLISH_OK {triangles} triangles; 12 render-only cells; all brush and battle anchors preserved");
        }
    }
}
