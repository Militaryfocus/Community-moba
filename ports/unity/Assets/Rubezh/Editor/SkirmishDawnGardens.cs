using Rubezh.Preview;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private static Vector3 DawnAcross(Vector3 d) => new Vector3(-d.z, 0, d.x);
        private static Vector3 DawnMirror(Vector3 p) => new Vector3(-p.z, p.y, -p.x);

        // A creased blade with an arched spine. Keep the two halves separate
        // so the sun catches the fold, even at the battle camera's distance.
        private static void DawnBlade(LandscapeMesh m, Vector3 start, Vector3 tip, float width,
            float arch, Color foot, Color edge, Color light)
        {
            var cross = DawnAcross(tip - start).normalized * width;
            var rib = Vector3.Lerp(start, tip, .56f) + Vector3.up * arch;
            var left = rib + cross - Vector3.up * (.35f * width);
            var right = rib - cross - Vector3.up * (.23f * width);
            m.Triangle(start, left, rib, foot, edge, light);
            m.Triangle(start, rib, right, foot, light, edge);
            m.Triangle(rib, left, tip, light, edge, light);
            m.Triangle(rib, tip, right, light, light, edge);
        }

        private static void DawnFrond(LandscapeMesh m, Vector3 root, Vector3 axis, float span, float rise)
        {
            var cross = DawnAcross(axis);
            var dark = new Color(.032f, .155f, .105f);
            var leaf = new Color(.084f, .34f, .17f);
            var lime = new Color(.48f, .69f, .21f);
            var previous = root;
            var thread = cross * (span * .018f);
            for (int j = 0; j < 4; j++)
            {
                float t = .19f + j * .20f;
                var at = root + axis * (t * span) + Vector3.up * (rise * t * (2.65f - 2.24f * t));
                var rim = Color.Lerp(leaf, lime, t);
                m.Quad(previous - thread, previous + thread, at + thread, at - thread, leaf, rim);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var end = at + (axis * (.18f + .022f * sign) + cross * (sign * (.30f - .17f * t))) * span;
                    end.y -= rise * (.08f + .05f * sign);
                    DawnBlade(m, at, end, span * (.086f - .04f * t), rise * .086f, dark, leaf, rim);
                }
                previous = at;
            }
            DawnBlade(m, previous, root + axis * span + Vector3.up * (.37f * rise),
                .06f * span, .04f * rise, dark, leaf, lime);
        }

        // An open flower and a smaller lateral bloom. The cooler and warmer
        // varieties identify the two sanctuaries, independent of player team.
        private static void DawnBloom(LandscapeMesh m, Vector3 root, Vector3 cup, float radius,
            float phase, bool cool, bool open)
        {
            var stalk = new Color(.12f, .33f, .12f);
            var bell = cool ? new Color(.022f, .27f, .36f) : new Color(.56f, .105f, .056f);
            var face = cool ? new Color(.10f, .68f, .69f) : new Color(.98f, .395f, .084f);
            var lip = cool ? new Color(.68f, .99f, .88f) : new Color(1f, .81f, .43f);
            var pollen = new Color(1f, .68f, .10f);
            var crown = cup + Vector3.up * (.47f * radius);
            for (int i = 0; i < 6; i++)
            {
                float a = phase + i * Mathf.PI / 3, b = a + Mathf.PI / 3;
                var seedA = Polar(cup, .20f * radius, a, .31f * radius);
                var seedB = Polar(cup, .20f * radius, b, .31f * radius);
                m.Triangle(crown, seedB, seedA, new Color(1f, .95f, .58f), pollen, pollen);
                m.Triangle(cup, seedA, seedB, bell, pollen, pollen);
                float reach = (i % 2 == 0 ? 1f : .89f) * radius;
                DawnBlade(m, cup, Polar(cup, reach, a, radius * .25f),
                    radius * .32f, radius * .13f, bell, face, lip);
                if (open)
                    DawnBlade(m, cup, Polar(cup, radius * .61f, a + Mathf.PI / 6, radius * .46f),
                        radius * .195f, radius * .08f, face, lip, new Color(1f, .97f, .77f));
                if (i % 2 != 0) continue;
                float next = a + 2f * Mathf.PI / 3;
                float w = radius * .09f;
                m.Quad(Polar(root, w, next, 0), Polar(root, w, a, 0),
                    Polar(cup, w, a, 0), Polar(cup, w, next, 0), stalk, bell);
            }
        }

        private static void DawnCluster(LandscapeMesh m, Vector3 root, float angle, float size,
            float rise, bool cool)
        {
            var outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var tangent = DawnAcross(outward);
            var deep = new Color(.021f, .11f, .077f);
            var jade = new Color(.062f, .31f, .178f);
            var sage = new Color(.33f, .56f, .22f);
            for (int i = 0; i < 7; i++)
            {
                float a = angle + i * 2.4f;
                var tip = Polar(root, size * (.83f + .13f * Mathf.Sin(3 * a)), a, rise * (.42f + .08f * (i % 3)));
                DawnBlade(m, root, tip, .215f * size, .24f * rise, deep, jade, sage);
            }
            DawnFrond(m, root, (tangent - .24f * outward).normalized, size * 1.74f, rise);
            DawnFrond(m, root, (-tangent - .16f * outward).normalized, size * 1.47f, rise * .90f);
            var cup = root + outward * (.09f * size) + Vector3.up * rise;
            var bud = root + (.22f * outward - .81f * tangent) * size + Vector3.up * (.79f * rise);
            DawnBloom(m, root, cup, size * .67f, angle, cool, true);
            DawnBloom(m, root, bud, size * .37f, angle + .42f, cool, false);
        }

        private static void CreateDawnGardens(GameObject root, SkirmishView.Map map, Material paint)
        {
            var spirit = ReadSpiritArtSites();
            var sanctuary = (spirit[0] + spirit[1]) * .5f;
            int total = 0;
            for (int region = 0; region < 2; region++)
            {
                bool cool = region == 0;
                var bed = new LandscapeMesh();
                var twin = new LandscapeMesh();
                bool InRegion(float[] p) => p[0] + p[1] < 0 && (p[0] < p[1]) == cool;

                // Rock pockets face gaps in the existing boulders. Keep the
                // entire silhouette, including fern tips, inside the ledge.
                foreach (var island in map.obstacles)
                {
                    if (!InRegion(island.pos)) continue;
                    float r = island.radius;
                    var center = new Vector3(island.pos[0], -.036f, island.pos[1]);
                    int first = bed.Points.Count;
                    bool outer = center.sqrMagnitude > 144f;
                    for (int k = 0; k < 2; k++)
                    {
                        float degrees = outer ? (k == 0 ? 120 : 330) :
                            cool ? (k == 0 ? 345 : 150) : (k == 0 ? 30 : 225);
                        float angle = degrees * Mathf.Deg2Rad;
                        var basePoint = Polar(center, r * .755f, angle, 0);
                        DawnCluster(bed, basePoint, angle, r * (k == 0 ? .227f : .20f), k == 0 ? .69f : .54f, cool);
                    }
                    for (int j = first; j < bed.Points.Count; j++)
                    {
                        var d = bed.Points[j] - center;
                        if (d.x * d.x + d.z * d.z >= r * r)
                            throw new BuildFailedException("Dawn garden exceeds its island.");
                    }
                }

                // Low flowers only, outside the camp paths and combat inlays.
                void Meadow(Vector2 point, float radius, float degrees, float size)
                {
                    float angle = degrees * Mathf.Deg2Rad;
                    var start = Polar(new Vector3(point.x, -.126f, point.y), radius, angle, 0);
                    DawnCluster(bed, start, angle, size, .303f, cool);
                }
                foreach (var camp in map.side_camps.sites)
                {
                    if (!InRegion(camp.center)) continue;
                    var at = new Vector2(camp.center[0], camp.center[1]);
                    bool buff = camp.reward == "purple" || camp.reward == "orange";
                    if (buff) Meadow(at, 2.95f, cool ? 120 : 330, .44f);
                    else Meadow(at, 2.10f, cool ? 300 : 150, .48f);
                }
                var court = cool ? sanctuary : new Vector2(map.strazh.pos[0], map.strazh.pos[1]);
                Meadow(court, 4.9f, cool ? 173 : 158, .45f);
                Meadow(court, 4.9f, cool ? 286 : 263, .38f);

                // Reflect across x = -z, reversing winding to preserve the
                // lit face. No new material, alpha cards, shadow pass or LOD.
                var p = bed.Points;
                var c = bed.Colors;
                for (int j = 0; j < p.Count; j += 3)
                    twin.Triangle(DawnMirror(p[j]), DawnMirror(p[j+2]), DawnMirror(p[j+1]), c[j], c[j+2], c[j+1]);
                foreach (var cell in new[] { bed, twin })
                {
                    foreach (var v in cell.Points)
                        foreach (var zone in map.brushes)
                        {
                            float x = (v.x - zone.pos[0]) / zone.radii[0];
                            float z = (v.z - zone.pos[1]) / zone.radii[1];
                            if (x*x + z*z < 1f)
                                throw new BuildFailedException("Dawn garden enters tactical cover.");
                        }
                    total += cell.Triangles.Count / 3;
                    if (total > 8000) throw new BuildFailedException("Dawn garden triangle budget exceeded.");
                    int index = region * 2 + (cell == bed ? 0 : 1);
                    PersistLandscapeCell(root, "DawnGarden-" + index, cell, paint, false);
                }
            }
            Debug.Log($"DAWN_GARDENS_OK: four mirrored garden cells, {total} triangles");
        }
    }
}
