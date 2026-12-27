using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Everything except the cover material is baked in the editor. Separate
        // random streams keep the shape of each outcrop independent of batching.
        private sealed class JadeWild
        {
            const float Turn = 2f * Mathf.PI;
            readonly LandscapeMesh m;
            readonly System.Random rng;
            static readonly Vector3 Up = Vector3.up;
            public JadeWild(LandscapeMesh mesh, int seed)
            {
                m = mesh;
                rng = new System.Random(seed);
            }

            float R(float low, float high) => low + (high - low) * (float)rng.NextDouble();
            static Color C(int n) => new Color((n >> 16) / 255f, ((n >> 8) & 255) / 255f, (n & 255) / 255f);
            static Color Tint(Color c, float f) => new Color(c.r * f, c.g * f, c.b * f);
            static Vector3 D(float a) => new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            static Vector3 Side(Vector3 d) => new Vector3(-d.z, 0, d.x);

            // Ribbons of folded leaves, with a different stroke on either side
            // of the vein. Tip and shoulder bend independently.
            void Blade(Vector3 foot, Vector3 tip, Vector3 across, float bend, Color shade, Color face, Color lit)
            {
                var joint = Vector3.Lerp(foot, tip, .54f) + Up * bend;
                var ridge = joint + Up * (across.magnitude * .35f);
                var l = joint + across;
                var r = joint - across;
                m.Triangle(foot, l, ridge, shade, face, lit);
                m.Triangle(foot, ridge, r, shade, lit, face);
                m.Triangle(ridge, l, tip, lit, face, lit);
                m.Triangle(ridge, tip, r, lit, lit, face);
            }

            void Rosette(Vector3 o, float r, int count, bool flowers)
            {
                float phase = R(0, Turn);
                var baseColor = C(0x123636);
                for (int j = 0; j < count; j++)
                {
                    var d = D(phase + j * 2.4f);
                    float t = (float)j / count;
                    var end = o + d * (r * (1f - .60f * t)) + Up * (r * (.30f + .65f * t) * R(.73f, 1.22f));
                    Blade(o, end, Side(d) * (r * R(.122f, .232f)), r * .24f, baseColor,
                        Color.Lerp(C(0x195b49), C(0x44784e), t), Color.Lerp(C(0x337c5c), C(0x87a64c), t));
                }
                if (!flowers) return;
                for (int i = 0; i < 3; i++)
                {
                    var bud = o + (D(phase + i * 2.12f) * .38f + Up * R(.74f, 1.08f)) * r;
                    var stem = D(phase + i * 2.12f) * (r * .019f);
                    m.Quad(o - stem, o + stem, bud + stem, bud - stem, baseColor, C(0x9aa448));
                    for (int k = 0; k < 5; k++)
                    {
                        var d = D(k * Turn / 5 + phase);
                        var point = bud + (d + .38f * Up) * (r * .32f);
                        var edge = Side(d) * (.123f * r);
                        m.Triangle(bud, point + edge, point - edge, C(0xffbe40), C(0xe18b4e), C(0xf3cb90));
                    }
                }
            }

            // One drooping shoot with paired lanceolate leaves. Shorter
            // leaflets near the tip keep the silhouette open over a ledge.
            void Fern(Vector3 foot, Vector3 axis, float span, float fall, float light)
            {
                var side = Side(axis);
                var ink = C(0x133b34);
                float curl = R(-.29f, .29f);
                var bud = Tint(Color.Lerp(C(0x6ab790), C(0xc8cb62), R(0, 1)), light);
                var leaf = Tint(C(0x247151), light);
                var prev = foot;
                const int pairs = 5;
                for (int i = 1; i <= pairs; i++)
                {
                    float t = (float)i / pairs;
                    var mid = foot + (axis + side * (curl * t)) * (span * t)
                        + Up * (span * .97f * t * (1 - t) - fall * t*t);
                    var width = side * (span * .022f);
                    m.Quad(prev - width, prev + width, mid + width, mid - width, leaf, bud);
                    for (int j = -1; j <= 1; j += 2)
                    {
                        var dir = (side * j + axis * R(.28f, .84f)).normalized;
                        float length = (.77f - .54f * t) * span * R(.82f, 1.18f);
                        var end = mid + dir * length + Up * (.09f * length - .19f * fall * t);
                        Blade(mid, end, Side(dir) * (length * .215f), span * .11f, ink, leaf, bud);
                    }
                    prev = mid;
                }
            }

            // Outward-facing laminae. The same fracture crosses several
            // strata, then tilts back at a bright mineral lip under the moss.
            void Shelf(Vector3 o, Vector3 axis, float width, float depth, float height, int sides, bool moss)
            {
                var cross = Side(axis);
                var rock = Color.Lerp(C(0x495d62), C(0x64756f), R(0, 1));
                var cap = moss ? Color.Lerp(C(0x495d3a), C(0x758644), R(0, 1)) : C(0x7b8985);
                var previous = new Vector3[sides];
                var current = new Vector3[sides];
                var rim = new Vector3[sides];
                var twist = R(-.16f, .16f);
                float grade = R(-.245f, .245f);
                var lean = axis * (width * R(-.20f, .20f)) + cross * (depth * R(-.22f, .22f));
                for (int i = 0; i < sides; i++)
                {
                    float a = (i + .28f + R(-.17f, .17f)) * Turn / sides;
                    float u = Mathf.Cos(a), v = Mathf.Sin(a);
                    float notch = R(.74f, 1.12f);
                    rim[i] = (axis * (width * u) + cross * (depth * v)) * notch
                        + Up * (height * (grade * u + twist * v + R(-.045f, .045f)));
                    previous[i] = o + (rim[i] - Up * rim[i].y) * 1.04f;
                }
                Color below = C(0x1a353e);
                for (int layer = 0; layer < 4; layer++)
                {
                    float y = layer == 0 ? .43f : layer == 1 ? .57f : layer == 2 ? .87f : 1f;
                    float s = layer == 0 ? .81f : layer == 1 ? 1.04f : layer == 2 ? .87f : .68f;
                    Color above = layer == 0 ? Tint(rock, .71f) : layer == 1 ? Tint(rock, 1.22f) :
                        layer == 2 ? rock : Color.Lerp(cap, C(0xbcd3b3), moss ? .22f : .46f);
                    for (int i = 0; i < sides; i++)
                        current[i] = o + rim[i] * s + (Up * height + lean) * y;
                    for (int i = 0; i < sides; i++)
                    {
                        int j = (i + 1) % sides;
                        float value = R(.77f, 1.11f);
                        m.Quad(previous[j], previous[i], current[i], current[j], Tint(below, value), Tint(above, value));
                    }
                    below = layer == 1 ? Tint(rock, .53f) : above;
                    var temp = previous;
                    previous = current;
                    current = temp;
                }
                var peak = o + Up * (height * 1.02f) + lean;
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    m.Triangle(peak, previous[j], previous[i], cap, Tint(cap, R(.87f, 1.09f)), below);
                    if (moss && i % 3 == 0)
                    {
                        // Trailing tufts fastened to a stone lip.
                        var edge = Vector3.Lerp(previous[i], previous[j], .44f);
                        var outwards = (edge - peak);
                        outwards.y = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            var side = Side(outwards).normalized;
                            var tip = edge + outwards * R(.26f, .48f) + side * ((k - 1.5f) * .14f * depth)
                                - Up * (height * R(.12f, .48f));
                            Blade(edge, tip, side * (depth * .10f), height * .085f, cap, C(0x245d42), C(0x528550));
                        }
                    }
                }
            }

            void Bough(Vector3 a, Vector3 b, Vector3 c, float trunk, int sides)
            {
                var dark = C(0x312d38);
                var wood = C(0x684942);
                var glint = C(0x996c4e);
                for (int k = 0; k < sides; k++)
                {
                    var l = D(k * Turn / sides) * trunk;
                    var r = D((k + 1) * Turn / sides) * trunk;
                    var curl = Color.Lerp(wood, glint, R(0, .78f));
                    m.Quad(a + r, a + l, b + l * .63f, b + r * .63f, dark, curl);
                    m.Quad(b + r * .63f, b + l * .63f, c + l * .23f, c + r * .23f, curl, wood);
                }
            }

            // Each bough has a deep shadow under the crown, an uneven ridge
            // of lighter leaves, then individual sprays breaking the contour.
            // Keep the sun-facing tips warm across the whole stand.
            void Cloud(Vector3 o, Vector3 d, float size, int kind, float light)
            {
                var shade = C(0x0b2d36);
                var core = Tint(kind == 1 ? C(0x256249) : C(0x134d49), light);
                var face = Tint(kind == 1 ? C(0x518648) : C(0x23795c), light);
                var rim = Tint(kind == 1 ? C(0xbfcb62) : C(0x84b971), light);
                var side = Side(d);
                var foot = o - Up * (size * .34f);
                var apex = o + (Up * R(.39f, .61f) - d * .14f) * size;
                float width = R(.61f, .91f);
                float phase = R(0, Turn);
                const int sides = 7;
                var edge = new Vector3[sides];
                var upper = new Vector3[sides];
                for (int k = 0; k < sides; k++)
                {
                    float angle = phase + Turn * k / sides + R(-.16f, .16f);
                    var lobe = side * Mathf.Cos(angle) - d * (Mathf.Sin(angle) * width);
                    edge[k] = o + (lobe * R(.80f, 1.11f) + Up * R(-.14f, .04f)) * size;
                    upper[k] = o + (lobe * R(.46f, .78f) + Up * R(.16f, .34f)) * size;
                }
                for (int k = 0; k < sides; k++)
                {
                    int j = (k + 1) % sides;
                    var lip = Vector3.Lerp(edge[k], edge[j], .50f);
                    var radial = (lip - o).normalized;
                    var sun = Color.Lerp(face, rim, Mathf.Clamp01(.49f - .33f * radial.x - .21f * radial.z));
                    var mid = Color.Lerp(core, face, R(.39f, .87f));
                    m.Triangle(foot, edge[k], edge[j], shade, shade, core);
                    m.Quad(edge[j], edge[k], upper[k], upper[j], core, mid);
                    m.Triangle(apex, upper[j], upper[k], face, mid, Color.Lerp(mid, sun, .36f));
                    var across = (edge[j] - edge[k]) * .24f;
                    var spray = Vector3.Lerp(upper[k], upper[j], .54f);
                    // Fan the leaflets along each lobe, keeping a few clear
                    // breaks between clusters rather than a regular star.
                    int count = k % 3 == 0 ? 2 : 3;
                    for (int n = 0; n < count; n++)
                    {
                        float u = n - .5f * (count - 1);
                        var baseLeaf = spray + across * u;
                        var tip = lip + across * (u * 1.61f)
                            + (radial * R(.16f, .49f) + Up * R(-.17f, .22f)) * size;
                        m.Triangle(baseLeaf - across, baseLeaf + across, tip, core, mid,
                            Color.Lerp(face, sun, R(.13f, .92f)));
                    }
                    var joint = Vector3.Lerp(apex, upper[k], .54f);
                    var bud = upper[k] + (radial * R(.19f, .46f) + Up * R(.12f, .35f)) * size;
                    var fork = Vector3.Lerp(joint, bud, .58f);
                    var highLeaf = Color.Lerp(sun, rim, .26f);
                    m.Triangle(joint - across, joint + across, bud, mid, face, sun);
                    // Smaller oblique leaflets put fine strokes over the
                    // broad planes. Vary their spacing between neighbouring fans.
                    for (int n = -1; n <= 1; n += 2)
                    {
                        var twig = fork + across * (n * R(1f, 1.92f));
                        var tip = twig + (radial * R(.09f, .22f) + Up * R(.07f, .21f)) * size;
                        m.Triangle(joint, fork, tip, core, face, highLeaf);
                    }
                    if (kind == 2 && k % 3 == 0)
                    {
                        // Five pale apricot petals are visible against teal
                        // leaves without a texture, cutout or second pass.
                        var center = Vector3.Lerp(joint, bud, .72f);
                        float bloom = size * R(.59f, 1.07f);
                        for (int petal = 0; petal < 5; petal++)
                        {
                            var ray = D((petal + .22f * k) * Turn / 5f);
                            var end = center + (ray * .18f + Up * .08f) * bloom;
                            var edgePetal = Side(ray) * (bloom * .096f);
                            m.Triangle(center, end + edgePetal, end - edgePetal,
                                C(0xffb03f), C(0xf38972), C(0xffe6c1));
                        }
                    }
                }
            }

            void Pine(Vector3 root, Vector3 d, float span, float height, int kind)
            {
                var side = Side(d);
                float lean = R(-.36f, .36f);
                var twist = root - d * (span * .33f) + Up * (height * .35f);
                var turn = root + d * (span * .17f) + Up * (height * .61f);
                var neck = root + side * (lean * span) + Up * (height * .76f);
                var crown = root + (d * .26f + side * lean) * span + Up * height;
                Bough(root, twist, turn, span * .17f, 6);
                Bough(Vector3.Lerp(twist, turn, .70f), neck, crown, span * .085f, 4);
                float phase = R(0, Turn);
                for (int i = 0; i < 4; i++)
                {
                    float a = phase + i * 2.4f;
                    var reach = d * Mathf.Cos(a) + side * Mathf.Sin(a);
                    float length = span * R(.77f, 1.05f) * (1f - .12f * i);
                    var fork = Vector3.Lerp(twist, turn, .13f + .25f * i);
                    var bud = fork + reach * length + Up * (height * (.15f + .046f * i));
                    Bough(fork, fork + reach * (length * .72f) + Up * (.035f * height), bud, span * .066f, 3);
                    Cloud(bud, reach, span * R(.60f, .85f), i < 2 ? 0 : kind, .69f + i * .077f);
                }
                Cloud(crown, d, span * R(.66f, .89f), kind, 1f);
                Cloud(crown + (side * .57f - d * .24f - Up * .08f) * span, side, span * .48f, 0, .94f);
            }

            // The follow camera is 9.35 m back, with up to 2.65 m of aim
            // offset over 10.9 m above the torso. At height h above the
            // torso the projected position moves .86 h in depth and up to
            // .25 h in any direction. Keep it inside the padded disc:
            // x² + (z + back*h)² <= (radius - aim*h)². Scale the same
            // bound into brush space, using the short axis for free aim.
            static float ViewCeiling(float x, float z, float radius, float depth = 1f, float shortAxis = 1f)
            {
                float back = .86f / depth, aim = .25f / shortAxis;
                float a = back * back - aim * aim;
                float b = back * z + aim * radius;
                float c = x*x + z*z - radius*radius;
                float root = Mathf.Sqrt(Mathf.Max(0, b*b - a*c));
                // Rationalise the positive root for narrow, elongated reeds.
                return 1f + (b > 0 ? -c / (root + b) : (root - b) / a);
            }

            // Project only the outermost leaves back over the physical wall.
            // This smooth shoulder preserves folds and avoids collapsed faces.
            void Fit(int start, Vector3 center, float radius)
            {
                for (int i = start; i < m.Points.Count; i++)
                {
                    Vector3 p = m.Points[i], d = p - center;
                    d.y = 0;
                    float r = d.magnitude / radius;
                    if (r > .82f)
                    {
                        float u = r - .82f;
                        p += d * ((.82f + .18f * u / (.18f + u)) / r - 1f);
                    }
                    // At the follow camera's pitch a player skimming the far
                    // edge of a grove must still see their shoulders. Keep
                    // the front of the canopy tall, taper the back in depth.
                    float ceiling = ViewCeiling(p.x - center.x, p.z - center.z, radius + .30f);
                    float excess = p.y - ceiling + .26f;
                    if (excess > 0) p.y = ceiling - .26f / (1 + excess / .26f);
                    m.Points[i] = p;
                    m.UV[i] = new Vector2(p.x, p.z);
                }
            }

            // Swept bark with a fluted cross section. Tangents use a fixed
            // lateral vector so the highlights continue across each bend.
            void Root(Vector3 a, Vector3 b, Vector3 c, Vector3 e, float diameter, float tip, int sides = 8)
            {
                var run = e - a;
                run.y = 0;
                var side = Side(run.normalized);
                var bark = new Color[sides];
                var previous = new Vector3[sides];
                var ring = new Vector3[sides];
                float roll = R(-.42f, .42f);
                for (int j = 0; j < sides; j++)
                    bark[j] = Color.Lerp(C(0x47382d), C(0x967446), R(.17f, .89f));
                bool log = sides >= 10;
                int steps = log ? 8 : 5;
                for (int k = 0; k <= steps; k++)
                {
                    float t = (float)k / steps, u = 1 - t;
                    var point = a * (u*u*u) + b * (3*u*u*t) + c * (3*u*t*t) + e * (t*t*t);
                    var tangent = ((b - a) * (u*u) + (c - b) * (2*u*t) + (e - c) * (t*t)).normalized;
                    var normal = Vector3.Cross(tangent, side).normalized;
                    var right = Vector3.Cross(normal, tangent);
                    float radius = diameter * .5f * Mathf.Lerp(1, tip, t);
                    for (int j = 0; j < sides; j++)
                    {
                        float angle = j * Turn / sides + roll * (t + .58f * Mathf.Sin(t * Turn));
                        float r = radius * (j % 2 == 0 ? 1f : .89f);
                        if (log) r *= 1f + .11f * Mathf.Sin(angle * 2 + t * Turn);
                        ring[j] = point + (right * Mathf.Cos(angle) + normal * Mathf.Sin(angle)) * r;
                    }
                    if (k == 0 && log)
                    {
                        // Only the main log shows a broken end. The branch
                        // roots start inside the trunk and end in the rock.
                        for (int j = 0; j < sides; j++)
                        {
                            int l = (j + 1) % sides;
                            var p = Vector3.Lerp(point, ring[j], .73f);
                            var q = Vector3.Lerp(point, ring[l], .73f);
                            m.Quad(ring[j], ring[l], q, p, C(0x49332b), C(0x91673d));
                            m.Triangle(point, p, q, C(0x422c26), C(0x997345), C(0xbe905c));
                        }
                    }
                    else if (k > 0)
                    {
                        for (int j = 0; j < sides; j++)
                        {
                            int l = (j + 1) % sides;
                            float light = Mathf.Clamp01(.49f + .5f * (ring[j].y - point.y) / radius);
                            var hue = Color.Lerp(C(0x382f2a), bark[j], .13f + .87f * light);
                            if (k <= 3 && light > .74f && j % 3 == 0)
                                hue = Color.Lerp(hue, C(0x66703b), .62f);
                            float glow = .92f + .12f * Mathf.Sin(j * 1.62f + t * Turn);
                            m.Quad(previous[j], previous[l], ring[l], ring[j], Tint(hue, glow), hue);
                        }
                    }
                    var temp = ring; ring = previous; previous = temp;
                }
                if (!log) return;
                for (int j = 0; j < sides; j++)
                {
                    int l = (j + 1) % sides;
                    var cut = C(0x997546);
                    m.Triangle(e, previous[j], previous[l], C(0x573f2d), cut, C(0xc29d69));
                }
            }

            // The profile is symmetric about its axis. When two stone
            // sections meet, their common cross section matches exactly.
            // End points are in the same disc as the start of the strip.
            void Parapet(Vector3 a, Vector3 b, Vector3 axis, float spanA, float spanB,
                float heightA, float heightB, bool cap)
            {
                var side = Side(axis);
                var ink = C(0x2d3f41);
                var baseStone = C(0x566564);
                var stone = C(0x778481);
                var edge = C(0xa6ad94);
                var bevel = C(0xb1b598);
                var gilt = C(0xb19350);
                var burnish = C(0xe0c586);
                float[] widths = { 1f, 1f, .81f, .66f, .58f, .78f, .79f, .65f, .49f, .42f, .37f };
                float[] levels = { 0, .28f, .41f, .41f, .71f, .79f, .83f, .96f, .97f, .948f, 1f };
                Color[] paint = { ink, baseStone, stone, ink, baseStone, ink, stone, edge, bevel, ink, edge };
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 End(bool first, int i)
                    {
                        var center = first ? a : b;
                        return center + side * ((first ? spanA : spanB) * s * widths[i])
                            + Up * (levels[i] * (first ? heightA : heightB));
                    }
                    for (int i = 1; i < widths.Length; i++)
                    {
                        var p = End(true, i - 1); var q = End(false, i - 1);
                        var r = End(false, i); var t = End(true, i);
                        var hue = i == 6 ? gilt : paint[i - 1];
                        var hi = i == 6 ? burnish : paint[i];
                        if (s > 0) m.Quad(p, q, r, t, hue, hi);
                        else m.Quad(q, p, t, r, hue, hi);
                        if (cap && levels[i] == levels[i - 1])
                            m.Triangle(b + Up * (heightB * levels[i]), q, r, paint[i - 1], paint[i], paint[i]);
                        else if (cap)
                            m.Quad(b + Up * (heightB * levels[i - 1]), q, r,
                                b + Up * (heightB * levels[i]), paint[i - 1], paint[i]);
                    }
                }
                a += Up * heightA; b += Up * heightB;
                m.Quad(a + side * (.37f * spanA), b + side * (.37f * spanB),
                    b - side * (.37f * spanB), a - side * (.37f * spanA), edge, stone);
            }

            // Carved leaf-shaped coping with a recessed centre. Only the
            // central keystone has surviving bronze inlay.
            void Keystone(Vector3 o, Vector3 axis, float span, float h, bool bronze)
            {
                var side = Side(axis);
                var below = new Vector3[8]; var above = new Vector3[8];
                var ink = C(0x3d4b48); var stone = C(0x819082);
                var trim = bronze ? C(0xae8b47) : stone;
                var gleam = bronze ? C(0xdac581) : C(0xa6af97);
                Color[] faces = { ink, stone, ink, stone, trim, gleam, stone, ink, gleam };
                float[] levels = { 0, .52f, .85f, .97f, 1.02f, 1.065f, 1.12f, 1.086f, 1.13f };
                float[] radii = { .95f, .69f, .74f, .99f, .98f, .93f, .78f, .64f, .55f };
                for (int i = 0; i < levels.Length; i++)
                {
                    for (int k = 0; k < 8; k++)
                    {
                        float a = Turn * k / 8;
                        float taper = k % 2 == 0 ? 1f : .89f;
                        above[k] = o + (side * Mathf.Cos(a) - axis * (.70f * Mathf.Sin(a))) *
                            (taper * radii[i] * span) + Up * (levels[i] * h);
                    }
                    if (i > 0)
                        for (int k = 0; k < 8; k++)
                        {
                            int j = (k + 1) % 8;
                            m.Quad(below[j], below[k], above[k], above[j], faces[i - 1], faces[i]);
                        }
                    var t = below; below = above; above = t;
                }
                var jewel = o + Up * (h * 1.16f);
                for (int i = 0; i < 8; i++)
                    m.Triangle(jewel, below[(i + 1) % 8], below[i], bronze ? C(0x388173) : stone,
                        stone, bronze ? C(0x395654) : C(0x97a58c));
                if (!bronze) return;
                var spine = side * (span * .48f);
                var wing = axis * (span * .14f);
                var raised = jewel + Up * .045f;
                m.Quad(jewel + spine, jewel + wing, raised, jewel - wing, trim, gleam);
                m.Quad(jewel - spine, jewel - wing, raised, jewel + wing, trim, gleam);
            }

            // Only overlapping discs share a span. The join lies strictly
            // inside their common chord. A pair of adjacent but disjoint
            // blockers must have a visible gap, even if it is very narrow.
            public void Join(Vector3 o, float r, Vector3 delta, float other, int style)
            {
                float distance = delta.magnitude;
                if (distance + .015f >= r + other || distance < .04f) return;
                var axis = delta.normalized;
                var side = Side(axis);
                float t = distance / (r + other);
                float min = Mathf.Min(r, other);
                float chord = Mathf.Sqrt(Mathf.Max(0, 1 - t*t)) * min;
                var stop = o + axis * (t * r);
                float width = Mathf.Min(chord * .945f, .85f);
                float height = Mathf.Min(min, 1.56f);
                if (style == 0)
                {
                    Parapet(o, stop, axis, Mathf.Min(.87f, r*.73f), width,
                        Mathf.Min(r * 1.12f, 1.64f), Mathf.Min(height * 1.12f, 1.64f), false);
                    return;
                }
                // A broken granite escarpment beneath the roots, with strata
                // that continue through the full overlap of the two rocks.
                var mid = o + axis * (r * .26f);
                float first = .76f * r;
                for (int s = -1; s <= 1; s += 2)
                {
                    var p = mid + side * (s * first);
                    var q = stop + side * (s * width);
                    var u = p - side * (first * .21f * s) + Up * (height * .43f);
                    var v = q - side * (width * .31f * s) + Up * (height * .39f);
                    var w = p - side * (first * .13f * s) + Up * (height * .55f);
                    var x = q - side * (width * .15f * s) + Up * (height * .51f);
                    var y = p - side * (first * .39f * s) + Up * (height * .88f);
                    var z = q - side * (width * .35f * s) + Up * (height * .81f);
                    if (s < 0) { (p, q) = (q, p); (u, v) = (v, u); (w, x) = (x, w); (y, z) = (z, y); }
                    m.Quad(p, q, v, u, C(0x273c3e), C(0x465854));
                    m.Quad(u, v, x, w, C(0x2b4040), C(0x859485));
                    m.Quad(w, x, z, y, C(0x5c716e), C(0xa2ac90));
                    m.Quad(y, z, s > 0 ? stop + Up * (.86f * height) : mid + Up * (.93f * height),
                        s > 0 ? mid + Up * (.93f * height) : stop + Up * (.86f * height),
                        C(0x8e9b7a), C(0x657445));
                }
            }

            public void Wall(Vector3 o, Vector3 d, float radius, bool leader, int style, int links)
            {
                var side = Side(d);
                var granite = C(0x556967);
                var shale = C(0x304747);
                var moss = C(0x45653d);
                // Jagged outer facets rise directly from the terrain, without
                // a plinth. The twenty low edges mark the exact collision lip.
                const int n = 20;
                var rim = new Vector3[n]; var feet = new Vector3[n];
                for (int k = 0; k < n; k++)
                {
                    float a = (k + .08f * R(-1,1)) * Turn / n;
                    float h = (.18f + .066f * Mathf.Sin(3 * a) + R(-.05f,.17f)) * radius;
                    feet[k] = Polar(o, radius, a, -.025f);
                    rim[k] = Polar(o, radius * R(.63f,.91f), a + R(-.12f,.12f), h);
                }
                var peak = o + Up * (.57f * radius);
                for (int k = 0; k < n; k++)
                {
                    int j = (k + 1) % n;
                    var c = Color.Lerp(granite, moss, R(.17f,.83f));
                    m.Quad(feet[j], feet[k], rim[k], rim[j], shale, c);
                    m.Triangle(peak, rim[j], rim[k], granite, Tint(c,1.10f), c);
                }
                int start = m.Points.Count;
                float high = Mathf.Min(radius * R(.74f,.99f), 1.48f);
                bool wall = style == 0;
                Shelf(o + side * (radius*.23f), d, radius * .95f, radius * .62f,
                    high * (wall ? .58f : .98f), 8, false);
                Shelf(o - side * (radius*.39f) - d * (radius*.21f), d, radius*.73f,
                    radius*.42f, high * (wall ? .56f : .71f), 7, true);
                // Three irregular spurs around the exposed skirt are enough
                // to break up the two overlapping shelves above.
                float phase = R(0, Turn);
                for (int j = 0; j < 3; j++)
                {
                    var p = D(phase + (j + R(-.22f,.22f)) * Turn / 3);
                    var bud = o + p * (radius * .74f);
                    float h = high * R(.35f,.71f);
                    Shelf(bud, Side(p), radius * R(.23f,.54f), radius * R(.18f,.31f), h, 5, j == 0);
                    if (j % 2 == 0)
                        Rosette(bud + Up * (.61f * h), Mathf.Min(radius*.29f,.42f), 5, false);
                    else
                        Fern(bud + Up * (.91f * h), (p + Side(p) * .68f).normalized, radius*.33f, h*.86f, .84f);
                }
                if (wall)
                {
                    float height = Mathf.Min(radius * 1.12f, 1.64f);
                    if (links < 2)
                    {
                        Parapet(o, o - d * (.79f * radius), -d, radius*.55f, radius*.44f, height,
                            height*.92f, true);
                        Keystone(o - d * (.56f * radius), d, radius*.48f, height, false);
                    }
                    if (links != 1)
                        Keystone(o, d, radius*.58f, height, true);
                    var bank = R(0, 1) < .5f ? side : -side;
                    var bush = o + bank * (.67f * radius) + Up * (.81f * high);
                    int kind = R(0, 1) < .25f ? 2 : 0;
                    Cloud(bush, bank, radius * R(.47f, .62f), kind, .94f);
                    Cloud(bush + d * (.45f * radius) - Up * (.27f * high), bank, radius * .36f, 0, .79f);
                    Cloud(bush - d * (.39f * radius) + Up * (.06f * high), d, radius * .32f, 1, .84f);
                    var ivy = o + d * (radius*.30f) + bank * (radius*.34f) + Up * (height*.962f);
                    Fern(ivy, (bank + d*.42f).normalized, radius*.46f, .92f, .85f);
                    Fern(ivy - d * .29f, (bank - d*.24f).normalized, radius*.32f, .69f, .91f);
                }
                else
                {
                    // A long exposed trunk bends over the escarpment.
                    // The bark splits into buttress roots around the seams.
                    float twist = R(0, 1) < .50f ? 1f : -1f;
                    var bend = side * (twist * radius);
                    var knot = o + bend * .12f + Up * (high * 1.10f);
                    Root(o - d * (radius * .88f) + bend * .43f + Up * (high * R(.32f,.78f)),
                        o - d * (radius * .56f) - bend * .84f + Up * (high * 1.48f),
                        o + d * (radius * .55f) + bend * .90f + Up * (high * 1.24f),
                        o + d * (radius * .94f) - bend * .26f + Up * (high * .86f),
                        radius * (style == 1 ? .74f : .62f), .51f, 10);
                    for (int j = -1; j <= 1; j += 2)
                    {
                        var reach = bend * j;
                        var elbow = d * (radius * R(.37f,.91f) * j);
                        var startRoot = knot + elbow * .42f;
                        var knee = o + reach * .84f - elbow * .18f + Up * (.61f * high);
                        var toe = o + reach * .90f - elbow * .70f;
                        Root(startRoot, knot - elbow + reach * .59f + Up * (.38f * high),
                            knee, toe, radius * R(.27f,.45f), .13f, 7);
                        Root(knot, knot + elbow * .78f + reach * .91f + Up * (.21f * high),
                            knee - elbow * .81f, toe - elbow * .46f, radius * .17f, .12f, 5);
                    }
                    int kind = style == 2 ? 1 : R(0, 1) < .24f ? 2 : 0;
                    if (leader)
                    {
                        var trunk = o - Vector3.forward * (radius * .18f) + Up * (.79f * high);
                        Pine(trunk, -d, radius * R(.78f, .97f), Mathf.Min(1.84f, radius * 1.18f), kind);
                    }
                    else
                    {
                        var shrub = o - d * (R(.23f, .49f) * radius) - bend * .28f + Up * (high * 1.36f);
                        Cloud(shrub, side, radius * R(.56f, .71f), kind, 1f);
                        Cloud(shrub + d * (.46f * radius) - Up * (.33f * high), d, radius * .55f, 0, .75f);
                        Cloud(shrub + bend * .48f - Up * (.14f * high), side, radius * .42f, 0, .82f);
                    }
                    Fern(knot + Up * (radius * .31f), side * twist, radius*.56f, high*.30f, .77f);
                    Fern(knot + d * (radius*.22f) + Up * (radius * .29f),
                        (d - side * twist * 1.44f).normalized, radius*.61f, high*.61f, .84f);
                    Rosette(o + d * (radius * .68f) + Up * (.95f * high), radius*.35f, 6, kind == 2);
                }
                Fit(start, o, radius);
            }

            // Three overlapping depths: low rim, tree platform and remote karst.
            // The southern edge stays under the camera's sight line even when
            // looking out over the last strip of playable floor.
            public void Rim(Vector3 border, Vector3 outward, Vector3 along, float span, int index, float gateStart)
            {
                int start = m.Points.Count;
                float height = R(1.16f, 3.39f);
                var front = border + outward * R(1.78f, 2.97f);
                var back = border + outward * 5.41f + along * R(-1.29f, 1.29f);
                Shelf(front, along, span * R(.61f, .85f), R(1.63f, 2.56f), height, 9, true);
                Shelf(front - outward * .61f + along * (span * .37f), along, span * .44f, 1.42f, height * R(.38f, .78f), 7, true);
                Shelf(back, along, span * .82f, 3.13f, height * 1.58f, 8, false);
                Shelf(border + outward * 10.84f, along, span, 4.43f, R(4.08f, 9.48f), 7, index % 3 == 0);
                int palette = index % 7 == 3 ? 2 : index % 3 == 0 ? 1 : 0;
                Pine(back + Up * (1.31f * height), along, R(2.36f, 3.68f), R(2.86f, 4.97f), palette);
                // Lower crowns overlap the face of the next ledge so the
                // high trees and the strip of foliage read as one forest.
                var stand = front + along * (span * R(.16f, .42f)) + Up * (height * .85f);
                Cloud(stand, along, R(1.67f, 2.45f), 0, .71f);
                Cloud(stand + Up * .70f - along * .67f, -outward, R(1.32f, 1.88f), palette, .97f);
                for (int i = 0; i < 2; i++)
                {
                    var at = front + along * (i == 0 ? -1.43f : .61f) - outward * R(.79f, 1.51f);
                    Cloud(at + Up * (height * R(.75f, 1.08f)), -outward, R(.92f, 1.68f), i, R(.71f, 1f));
                    Rosette(at - .43f * outward + Up * (height * .78f), R(.85f, 1.18f), 7, index % 4 == 0);
                }
                // Serrated ferns break the hard lower edge of the outer
                // escarpment without borrowing any of the lane's width.
                var crown = front - outward * 1.22f + Up * (height * .87f);
                Fern(crown, (along * .74f - outward).normalized, 1.27f, height * .64f, .76f);
                for (int i = start; i < m.Points.Count; i++)
                {
                    var p = m.Points[i];
                    float depth = Vector3.Dot(p - border, outward);
                    if (depth < .70f)
                    {
                        float near = .02f + .68f / (1f + (.70f - depth) / .68f);
                        p += outward * (near - depth);
                        depth = near;
                    }
                    float gate = Vector3.Dot(p, along);
                    float bend = gateStart - 1.5f;
                    if (gate > bend)
                        p -= along * (gate - gateStart + 1.5f / (1f + (gate - bend) / 1.5f));
                    // The outer ground drops .34 metres per metre. Extend
                    // only the shelf feet. Start at the boundary, before the
                    // first sloping tile, to overlap the coarse corner grid.
                    if (p.y <= border.y + .001f)
                    {
                        float alongEdge = Mathf.Abs(Vector3.Dot(p, along)) - Vector3.Dot(border, outward);
                        float drop = Mathf.Max(depth, alongEdge);
                        if (alongEdge > 0) drop += 2f;
                        p.y -= drop * .34f;
                    }
                    if (outward.z < 0 && p.y > 0)
                    {
                        float limit = depth * .59f;
                        p.y = p.y * limit / Mathf.Sqrt(limit * limit + p.y * p.y);
                    }
                    m.Points[i] = p;
                    m.UV[i] = new Vector2(p.x, p.z);
                }
            }

            // A low broken seam between the cliff foot and the ground.
            // Neither side of a hiding place gets extra cover from flowers.
            public void Fringe(SkirmishView.Map map,Vector3 center,float radius)
            {
                float phase=R(0,Turn);
                for(int i=0;i<7;i++)
                {
                    var d=D(phase+i*2.4f+R(-.22f,.22f));
                    var origin=center+d*(radius+R(.04f,.42f));
                    bool free=true;
                    foreach(var b in map.brushes)
                    {
                        float x=(origin.x-b.pos[0])/(b.radii[0]+.62f);
                        float z=(origin.z-b.pos[1])/(b.radii[1]+.62f);
                        if(x*x+z*z<1.1f)free=false;
                    }
                    foreach(var o in map.obstacles)
                    {
                        float x=origin.x-o.pos[0],z=origin.z-o.pos[1];
                        if(x*x+z*z<o.radius*o.radius)free=false;
                    }
                    foreach(var o in map.towers)
                    {
                        float x=origin.x-o.pos[0],z=origin.z-o.pos[1],r=o.radius+.47f;
                        if(x*x+z*z<r*r)free=false;
                    }
                    if(!free)continue;
                    Rosette(origin,R(.19f,.38f),6,i==0);
                    var tangent=Side(d);
                    for(int j=0;j<4;j++)
                    {
                        var pivot=origin+d*R(.10f,.39f)+tangent*R(-.33f,.33f)+Up*R(.027f,.041f);
                        var axis=D(R(0,Turn));
                        var edge=Side(axis)*R(.022f,.047f);
                        var end=pivot+axis*R(.077f,.17f)+Up*.012f;
                        var tint=i==0?C(0xf9a076):C(0x80a347);
                        m.Triangle(pivot-edge,end,pivot+edge,C(0x606d39),tint,C(0xa0ad6b));
                    }
                }
            }

            // All brush geometry is authored in a unit disk, then projected
            // into the simulation ellipse. Vertex alpha sets a safe wind
            // amplitude per vertex, including the very tips at the boundary.
            public void Reeds(Vector2 center, Vector2 radii)
            {
                int bunches = Mathf.Clamp(Mathf.RoundToInt(11 * radii.x * radii.y), 23, 36);
                float shortAxis = Mathf.Min(radii.x, radii.y);
                // Blade profiles keep a constant thickness and lean when the
                // designer lengthens a thicket along either world axis.
                Vector3 Scale(Vector3 d) => new Vector3(d.x / radii.x, 0, d.z / radii.y);
                for (int i = 0; i < bunches; i++)
                {
                    float a = 2.39996f * i + R(-.16f, .16f);
                    float ring = Mathf.Sqrt((float)i / bunches);
                    if (i == 0) a = -.25f * Turn;
                    var at = D(a) * (ring * .91f) - Up * .075f;
                    at.z -= .24f * (1f - ring*ring) / radii.y;
                    // Group the colours by tuft. A cool skirt and warmer,
                    // sunlit ridges keep tall cover distinct from low ferns.
                    float exposure = Mathf.Clamp01(.54f - .29f * at.x - .36f * at.z + R(-.27f, .27f));
                    var face = Color.Lerp(C(0x084454), C(0x116c5e), exposure);
                    var lime = Color.Lerp(C(0x278396), C(0x69be8a), exposure);
                    var shade = C(0x052738);
                    for (int j = 0; j < 6; j++)
                    {
                        var axis = D(a + Turn * j / 6 + R(-.22f, .22f));
                        var dir = Scale(axis);
                        float h = (2.79f - 1.45f * ring * ring) * (j == 0 ? 1f : R(.49f, .98f));
                        float stretch = R(.27f, .72f);
                        var cross = Scale(Side(axis)) * R(.083f, .144f);
                        var foot = at + dir * R(.025f, .145f);
                        var mid = foot + (dir * .23f + Scale(Vector3.right) * .06f) * stretch + Up * (h * .57f);
                        var ridge = mid - dir * .042f;
                        var tip = foot + (dir + Scale(Vector3.right) * .38f) * stretch + Up * h;
                        if (i == 0 && j == 0)
                        {
                            tip.x = .06f;
                            tip.z = -.98f / radii.y;
                        }
                        var l = mid + cross; var r = mid - cross;
                        var f = foot + cross * .78f; var g = foot - cross * .78f;
                        var bright = Color.Lerp(face, lime, .56f);
                        var glint = Tint(lime, .98f - .16f * axis.x - .12f * axis.z);
                        m.Triangle(f, l, ridge, shade, face, bright);
                        // Share a single base edge under the folded ridge.
                        m.Triangle(f, ridge, g, shade, bright, shade);
                        m.Triangle(g, ridge, r, shade, bright, face);
                        m.Triangle(l, tip, ridge, face, glint, bright);
                        m.Triangle(ridge, tip, r, bright, Tint(glint, .88f), face);
                    }
                }
                // Short, fanning skirts break the hard lower edge of an
                // otherwise vertical tuft, still fading with the same cover.
                const int skirts = 67;
                for (int k = 0; k < skirts; k++)
                {
                    var dir = D((k + R(-.35f, .35f)) * Turn / skirts);
                    var root = dir * R(.73f, .94f) - Up * .09f;
                    var tip = dir * R(1.04f, 1.31f) + Scale(Side(dir)) * R(-.55f, .32f) + Up * R(.39f, 1.42f);
                    Blade(root, tip, Scale(Side(dir)) * R(.094f, .18f), .10f,
                        C(0x06252c), C(0x0f474e), Color.Lerp(C(0x165861), C(0x2d8774), R(0, 1)));
                }
                for (int k = 0; k < m.Points.Count; k++)
                {
                    var p = m.Points[k];
                    float r = Mathf.Sqrt(p.x * p.x + p.z * p.z);
                    float u = r - .81f;
                    float reach = u > 0 ? .81f + .19f * u / (.19f + u) : r;
                    float f = r > 0 ? reach / r : 1f;
                    // Preserve tall cover in the middle. Lower the back
                    // gradually so blades do not hide an actor who just left
                    // the thicket, including during maximum wind.
                    float wind = Mathf.Clamp01((1f - reach) * shortAxis / .05f);
                    float safeRadius = 1f - .043f * wind / shortAxis;
                    float ceiling = ViewCeiling(p.x * f, p.z * f, safeRadius, radii.y, shortAxis);
                    float excess = p.y - ceiling + .10f;
                    if (excess > 0) p.y = ceiling - .10f / (1 + excess / .10f);
                    p.x = center.x + p.x * f * radii.x;
                    p.z = center.y + p.z * f * radii.y;
                    m.Points[k] = p;
                    m.UV[k] = new Vector2(p.x, p.z);
                    var c = m.Colors[k];
                    c.a = wind;
                    m.Colors[k] = c;
                }
            }
        }

        private static void BuildJadeWilds(GameObject root, SkirmishView.Map map, SkirmishView view, Material paint)
        {
            int total = 0;
            void Save(GameObject parent, string name, LandscapeMesh mesh, Material material, bool shadows)
            {
                int tris = mesh.Triangles.Count / 3;
                if (tris >= 19000) throw new BuildFailedException("Oversized wilds cell " + name);
                PersistLandscapeCell(parent, name, mesh, material, shadows);
                total += tris;
            }

            // Flood overlapping barriers once at bake time. The tallest rock
            // chooses the style for the whole ruin or grove. Bake and validate
            // every local patch before it is batched into its spatial cell.
            var group = new int[map.obstacles.Length];
            for (int i = 0; i < group.Length; i++)
            {
                group[i] = i;
                var a = map.obstacles[i];
                for (int j = 0; j < i; j++)
                {
                    if (group[i] == group[j]) continue;
                    var b = map.obstacles[j];
                    float x = b.pos[0] - a.pos[0], z = b.pos[1] - a.pos[1];
                    float sum = a.radius + b.radius;
                    if (x*x + z*z > sum*sum) continue;
                    int first = group[i], second = group[j];
                    int winner = map.obstacles[first].radius > map.obstacles[second].radius ? first : second;
                    for (int k = 0; k <= i; k++)
                        if (group[k] == first || group[k] == second) group[k] = winner;
                }
            }
            var cells = new LandscapeMesh[16];
            for (int i = 0; i < map.obstacles.Length; i++)
            {
                var obstacle = map.obstacles[i];
                var at = new Vector3(obstacle.pos[0], -.101f, obstacle.pos[1]);
                float r = obstacle.radius;
                int x = Mathf.Clamp(Mathf.FloorToInt((at.x / map.half_width + 1f) * 2f), 0, 3);
                int z = Mathf.Clamp(Mathf.FloorToInt((at.z / map.half_length + 1f) * 2f), 0, 3);
                int index = z * 4 + x;
                var mesh = cells[index] ??= new LandscapeMesh();
                var crown = map.obstacles[group[i]];
                float across = Mathf.Abs(crown.pos[0] + crown.pos[1]);
                float along = crown.pos[0] - crown.pos[1];
                int variant = System.Math.Abs(Mathf.RoundToInt(across * 177f + along * 233f));
                int style = variant % 5 < 2 ? 0 : variant % 5 < 4 ? 1 : 2;
                int seed = Mathf.RoundToInt(Mathf.Abs(at.x + at.z) * 173 + (at.x - at.z) * 83);
                var dir = new Vector3(Mathf.Cos(seed), 0, Mathf.Sin(seed));
                float best = 2.72f;
                int links = 0;
                int first = mesh.Points.Count;
                var wild = new JadeWild(mesh, seed + 4851);
                foreach (var other in map.obstacles)
                {
                    if (ReferenceEquals(obstacle, other)) continue;
                    var offset = new Vector3(other.pos[0] - at.x, 0, other.pos[1] - at.z);
                    float gap = offset.magnitude - r - other.radius;
                    if (gap < best && offset.sqrMagnitude > .0001f)
                    {
                        best = gap;
                        dir = offset.normalized;
                    }
                    if (gap >= -.015f) continue;
                    wild.Join(at, r, offset, other.radius, style);
                    links++;
                }
                wild.Wall(at, dir, r, group[i] == i, style, links);
                for (int j = first; j < mesh.Points.Count; j++)
                {
                    var d = mesh.Points[j] - at;
                    if (d.x*d.x + d.z*d.z > r*r + .0001f)
                        throw new BuildFailedException("Jade rock exceeds collision envelope.");
                }
            }
            for (int i = 0; i < cells.Length; i++)
                if (cells[i] != null) Save(root, "Jade-Walls-" + i, cells[i], paint, true);

            var fringes=new LandscapeMesh[4];
            for(int i=0;i<map.obstacles.Length;i++)
            {
                var o=map.obstacles[i];
                int sector=(o.pos[0]>0?1:0)+(o.pos[1]>0?2:0);
                var patch=fringes[sector]??=new LandscapeMesh();
                new JadeWild(patch,1277+i*41).Fringe(map,new Vector3(o.pos[0],-.050f,o.pos[1]),o.radius);
            }
            for(int i=0;i<fringes.Length;i++)
            {
                foreach(var p in fringes[i].Points)
                    if(p.y>.46f)throw new BuildFailedException("Flowers too tall for passable terrain");
                Save(root,"Jade-Fringe-"+i,fringes[i],paint,false);
            }

            for (int side = 0; side < 4; side++)
            {
                float sign = side % 2 == 0 ? 1f : -1f;
                bool horizontal = side >= 2;
                var outward = (horizontal ? Vector3.forward : Vector3.right) * sign;
                var along = (horizontal ? Vector3.right : Vector3.forward) * sign;
                float across = horizontal ? map.half_length : map.half_width;
                float extent = horizontal ? map.half_width : map.half_length;
                // The gate wall extends to 10.35 m behind each corner.
                float gateStart = extent - 10.20f;
                float span = (extent + 6f + gateStart) / 10f;
                for (int cell = 0; cell < 2; cell++)
                {
                    var mesh = new LandscapeMesh();
                    for (int n = cell * 5; n < cell * 5 + 5; n++)
                    {
                        var border = outward * across + along * (gateStart - (n + .5f) * span) - Vector3.up * .16f;
                        int id = side * 10 + n;
                        new JadeWild(mesh, 7847 + id * 423).Rim(border, outward, along, span, id, gateStart);
                    }
                    foreach (var p in mesh.Points)
                        if (Vector3.Dot(p, outward) <= across || Vector3.Dot(p, along) >= gateStart)
                            throw new BuildFailedException("Jade rim enters play or a gate.");
                    Save(root, "Jade-Rim-" + (side * 2 + cell), mesh, paint, false);
                }
            }

            string path = Generated + "/JadeGrass.mat";
            var shader = Require<Shader>("Assets/Rubezh/Art/JadeGrass.shader");
            var grass = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (grass == null) { grass = new Material(shader); AssetDatabase.CreateAsset(grass, path); }
            else grass.shader = shader;
            grass.SetFloat("_CoverReveal", 1f);
            EditorUtility.SetDirty(grass);
            view.brushCoverVisuals = new BrushCoverVisual[map.brushes.Length];
            for (int i = 0; i < map.brushes.Length; i++)
            {
                var b = map.brushes[i];
                var center = new Vector2(b.pos[0], b.pos[1]);
                var radii = new Vector2(b.radii[0], b.radii[1]);
                var mesh = new LandscapeMesh();
                new JadeWild(mesh, 3171 + i * 109).Reeds(center, radii);
                var zone = new GameObject("Jade cover " + i);
                zone.transform.SetParent(root.transform, false);
                Save(zone, "Jade-Reeds-" + i, mesh, grass, false);
                var cover = zone.AddComponent<BrushCoverVisual>();
                cover.Configure(center, radii, zone.GetComponentsInChildren<Renderer>(true));
                view.brushCoverVisuals[i] = cover;
            }
            Debug.Log($"JADE_WILDS_OK: {map.obstacles.Length} ledges, {map.brushes.Length} cover zones, {total} triangles");
        }
    }
}
