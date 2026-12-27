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
                        Color.Lerp(C(0x195b49), C(0x559944), t), Color.Lerp(C(0x60a665), C(0xc4d950), t));
                }
                if (!flowers) return;
                for (int i = 0; i < 3; i++)
                {
                    var bud = o + (D(phase + i * 2.12f) * .38f + Up * R(.74f, 1.08f)) * r;
                    for (int k = 0; k < 5; k++)
                    {
                        var d = D(k * Turn / 5 + phase);
                        var point = bud + (d + .38f * Up) * (r * .32f);
                        var edge = Side(d) * (.123f * r);
                        m.Triangle(bud, point + edge, point - edge, C(0xffbe40), C(0xff7656), C(0xffc09b));
                    }
                }
            }

            // Outward-facing laminae. The same fracture crosses several
            // strata, then tilts back at a bright mineral lip under the moss.
            void Shelf(Vector3 o, Vector3 axis, float width, float depth, float height, int sides, bool moss)
            {
                var cross = Side(axis);
                var rock = Color.Lerp(C(0x41626b), C(0x698079), R(0, 1));
                var cap = moss ? Color.Lerp(C(0x417a45), C(0x82a546), R(0, 1)) : C(0x7d968f);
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
                            Blade(edge, tip, side * (depth * .10f), height * .085f, cap, C(0x245d42), C(0x68a945));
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

            // Flattened fans grow in staggered tiers like windswept mountain
            // pines. Fine broken silhouettes use real geometry, no alpha cards.
            void Cloud(Vector3 o, Vector3 d, float size, int kind, float light)
            {
                var shade = kind == 2 ? C(0x713a4a) : C(0x0f343a);
                var core = Tint(kind == 2 ? C(0xbd4655) : kind == 1 ? C(0x428537) : C(0x19654c), light);
                var sun = Tint(kind == 2 ? C(0xffbfa5) : kind == 1 ? C(0xc0ce4e) : C(0x96c857), light);
                var side = Side(d);
                var foot = o - Up * (size * .28f);
                var apex = o + (Up * .40f - d * .12f) * size;
                const int sides = 12;
                var edge = new Vector3[sides];
                var upper = new Vector3[sides];
                for (int k = 0; k < sides; k++)
                {
                    float a = Turn * k / sides;
                    var lobe = side * Mathf.Cos(a) - d * (Mathf.Sin(a) * .72f);
                    edge[k] = o + (lobe * R(.82f, 1.16f) + Up * R(-.09f, .09f)) * size;
                    upper[k] = o + (lobe * R(.52f, .84f) + Up * R(.14f, .315f)) * size;
                }
                for (int k = 0; k < sides; k++)
                {
                    int j = (k + 1) % sides;
                    var face = Color.Lerp(core, sun, R(.03f, .60f));
                    m.Triangle(foot, edge[k], edge[j], shade, shade, core);
                    m.Quad(edge[j], edge[k], upper[k], upper[j], core, face);
                    m.Triangle(apex, upper[j], upper[k], sun, face, Color.Lerp(face, sun, .38f));
                    var lash = (edge[j] - edge[k]) * .29f;
                    var lip = Vector3.Lerp(edge[k], edge[j], .48f);
                    var point = lip + (lip - o) * R(.13f, .32f) + Up * (size * R(-.15f, .10f));
                    m.Triangle(upper[k], upper[j], point, core, face, Color.Lerp(face, sun, .55f));
                    // A second, broken rim of sunlit leaf tips.
                    var sprig = upper[k] + (lip - o) * R(.125f, .41f) + Up * (size * R(.07f, .21f));
                    var baseLeaf = Vector3.Lerp(apex, upper[k], .68f);
                    m.Triangle(baseLeaf - lash, baseLeaf + lash, sprig, core, face, sun);
                    if (kind == 2 && k % 3 == 0)
                    {
                        // Pinpricks of apricot blossom along flowering boughs.
                        var center = Vector3.Lerp(upper[k], sprig, .62f);
                        for (int petal = 0; petal < 5; petal++)
                        {
                            var radial = D((petal + .22f * k) * Turn / 5f);
                            var end = center + (radial * .16f + Up * .05f) * size;
                            var width = Side(radial) * (size * .085f);
                            m.Triangle(center, end + width, end - width, C(0xffbb63), C(0xffc9c0), C(0xfff2ce));
                        }
                    }
                }
            }

            void Pine(Vector3 root, Vector3 d, float span, float height, int kind)
            {
                var side = Side(d);
                var twist = root - d * (span * .33f) + Up * (height * .35f);
                var turn = root + d * (span * .17f) + Up * (height * .61f);
                var neck = root + (d * .008f + side * .10f) * span + Up * (height * .76f);
                var crown = root + d * (span * .35f) + Up * (height * 1.0f);
                Bough(root, twist, turn, span * .16f, 7);
                Bough(Vector3.Lerp(twist, turn, .70f), neck, crown, span * .075f, 6);
                for (int i = 0; i < 5; i++)
                {
                    float a = i * 2.4f;
                    var reach = d * Mathf.Cos(a) + side * Mathf.Sin(a);
                    float length = span * (.82f - i * .06f);
                    var fork = Vector3.Lerp(twist, turn, .13f + .25f * i);
                    var bud = fork + reach * length + Up * (height * (.17f + .025f * i));
                    Bough(fork, fork + reach * (length * .72f) + Up * (.035f * height), bud, span * .065f, 4);
                    Cloud(bud, reach, span * R(.41f, .56f), kind, .73f + i * .055f);
                }
                Cloud(crown, d, span * .53f, kind, 1f);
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
                        m.Points[i] = p;
                        m.UV[i] = new Vector2(p.x, p.z);
                    }
                }
            }

            public void Wall(Vector3 o, Vector3 d, float radius, bool tree, int kind)
            {
                var side = Side(d);
                // Low exposed strata define the movement limit. Only this
                // slender, partially buried edge follows the collision radius.
                const int n = 22;
                var rim = new Vector3[n];
                var heel = new Vector3[n];
                var hue = new Color[n];
                for (int k = 0; k < n; k++)
                {
                    float a = k * Turn / n;
                    heel[k] = Polar(o, radius, a, R(.048f, .061f));
                    rim[k] = Polar(o, radius * R(.80f, .99f), a, radius * R(.082f, .32f));
                    hue[k] = Color.Lerp(C(0x243f44), C(0x578349), R(.18f, .86f));
                }
                for (int k = 0; k < n; k++)
                {
                    int j = (k + 1) % n;
                    var a = heel[k]; var b = heel[j];
                    a.y = b.y = -.115f;
                    var foot = Color.Lerp(C(0x1e3936), hue[k], .35f);
                    m.Quad(b, a, heel[k], heel[j], foot, foot);
                    m.Triangle(heel[j], heel[k], rim[k], foot, foot, hue[k]);
                    m.Triangle(heel[j], rim[k], rim[j], foot, hue[k], hue[j]);
                    m.Triangle(o + Up * .35f, rim[j], rim[k], C(0x375347), hue[j], hue[k]);
                }
                // Small, split-off slabs interrupt the toe of the cliff.
                // Each fragment stays in the convex hull of the ground rim.
                for (int k = 0; k < n; k += 4)
                {
                    int j = (k + 1) % n, end = (k + 2) % n;
                    float shardHeight = radius * (.14f + .065f * Mathf.Sin(k + o.z * .7f));
                    var a = Vector3.Lerp(heel[k], o, .06f) + Up * (shardHeight * .66f);
                    var b = Vector3.Lerp(heel[j], o, .018f) + Up * shardHeight;
                    var c = Vector3.Lerp(heel[end], o, .16f) + Up * (shardHeight * 1.27f);
                    var corner = Vector3.Lerp(b, o, .32f) + Up * (shardHeight * .94f);
                    var dark = C(0x223944);
                    var glint = Color.Lerp(C(0x688379), hue[j], .32f);
                    m.Quad(heel[j], heel[k], a, b, dark, hue[j]);
                    m.Quad(heel[end], heel[j], b, c, dark, glint);
                    m.Triangle(corner, b, a, hue[k], glint, hue[j]);
                    m.Triangle(corner, c, b, hue[k], hue[end], glint);
                    m.Triangle(heel[k], corner, a, dark, hue[j], glint);
                    m.Triangle(heel[end], c, corner, dark, hue[j], hue[end]);
                }
                int start = m.Points.Count;
                for (int i = 1; i < n; i += 3)
                    Rosette(Vector3.Lerp(heel[i], rim[i], .33f), radius * R(.22f, .37f), 6, false);
                float h = Mathf.Min(radius * R(.63f, .94f), 1.34f);
                Shelf(o + side * (.14f * radius), d, radius, radius * .52f, h, 9, true);
                Shelf(o - side * (.36f * radius) + d * (.22f * radius), d, radius * .66f, radius * .45f, h * .72f, 8, false);
                Shelf(o - d * (.55f * radius), side, radius * .58f, radius * .395f, h * R(.67f, 1.42f), 7, true);
                for (int k = 0; k < 4; k++)
                {
                    var radial = D((k + R(.05f, .43f)) * Turn / 4);
                    var at = o + radial * (radius * .78f);
                    Shelf(at, Side(radial), radius * .30f, radius * .25f, h * R(.36f, .86f), 6, k % 2 == 0);
                    Rosette(at + Up * (.46f * h), radius * R(.31f, .48f), 8, k == 1 && kind != 2);
                }
                if (tree)
                    Pine(o + Up * (h * .69f), Side(d), radius * .84f, Mathf.Min(1.90f, radius * 1.28f), kind);
                else
                {
                    for (int i = 0; i < 3; i++)
                    {
                        var p = o + d * (radius * (.45f * i - .45f)) + side * (radius * .30f);
                        Cloud(p + Up * (h * .99f), side, radius * R(.28f, .44f), kind, R(.75f, .95f));
                    }
                }
                Fit(start, o, radius);
            }

            // Three overlapping depths: low rim, tree platform and remote karst.
            // The southern edge stays under the camera's sight line even when
            // looking out over the last strip of playable floor.
            public void Rim(Vector3 border, Vector3 outward, Vector3 along, float span, int index)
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
                Pine(back + Up * (1.31f * height), along, R(2.12f, 3.36f), R(2.86f, 4.97f), palette);
                for (int i = 0; i < 2; i++)
                {
                    var at = front + along * (i == 0 ? -1.43f : .61f) - outward * R(.79f, 1.51f);
                    Cloud(at + Up * (height * R(.75f, 1.08f)), -outward, R(.92f, 1.68f), i, R(.71f, 1f));
                    Rosette(at - .43f * outward + Up * (height * .78f), R(.85f, 1.18f), 7, index % 4 == 0);
                }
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
                    if (gate > 13.5f)
                        p -= along * (gate - 14.98f + 1.48f / (1f + (gate - 13.5f) / 1.48f));
                    if (outward.z < 0 && p.y > 0)
                    {
                        float limit = depth * .59f;
                        p.y = p.y * limit / Mathf.Sqrt(limit * limit + p.y * p.y);
                    }
                    m.Points[i] = p;
                    m.UV[i] = new Vector2(p.x, p.z);
                }
            }

            // All brush geometry is authored in a unit disk, then projected
            // into the simulation ellipse. Vertex alpha sets a safe wind
            // amplitude per vertex, including the very tips at the boundary.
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
                    Rosette(origin,R(.19f,.38f),6,i%3==0);
                    var tangent=Side(d);
                    for(int j=0;j<4;j++)
                    {
                        var pivot=origin+d*R(.10f,.39f)+tangent*R(-.33f,.33f)+Up*R(.027f,.041f);
                        var axis=D(R(0,Turn));
                        var edge=Side(axis)*R(.022f,.047f);
                        var end=pivot+axis*R(.077f,.17f)+Up*.012f;
                        var tint=i%3==0?C(0xf9a076):C(0xc1be51);
                        m.Triangle(pivot-edge,end,pivot+edge,C(0x8a7135),tint,C(0xffde93));
                    }
                }
            }

            public void Reeds(Vector2 center, Vector2 radii)
            {
                const int bunches = 27;
                for (int i = 0; i < bunches; i++)
                {
                    float a = 2.39996f * i + R(-.16f, .16f);
                    float ring = Mathf.Sqrt((float)i / bunches);
                    var at = D(a) * (ring * .87f) - Up * .075f;
                    var face = Color.Lerp(C(0x1f7953), C(0x79a73c), R(0, 1));
                    var lime = Color.Lerp(C(0x92cf55), C(0xefe77c), R(0, 1));
                    var shade = C(0x123f40);
                    for (int j = 0; j < 6; j++)
                    {
                        var dir = D(a + Turn * j / 6 + R(-.22f, .22f));
                        float h = (2.94f - 1.34f * ring * ring) * (j == 0 ? 1f : R(.49f, .98f));
                        float stretch = R(.27f, .56f);
                        var cross = Side(dir) * R(.082f, .158f);
                        var foot = at + dir * R(.025f, .145f);
                        var mid = foot + (dir * .29f + Vector3.right * .06f) * stretch + Up * (h * .59f);
                        var ridge = mid - dir * .044f;
                        var tip = foot + (dir + Vector3.right * .30f) * stretch + Up * h;
                        var l = mid + cross; var r = mid - cross;
                        var f = foot + cross * .51f; var g = foot - cross * .51f;
                        var bright = Color.Lerp(face, lime, .49f);
                        m.Triangle(f, l, ridge, shade, face, bright);
                        m.Triangle(f, ridge, foot, shade, bright, shade);
                        m.Triangle(foot, ridge, g, shade, bright, shade);
                        m.Triangle(g, ridge, r, shade, bright, face);
                        m.Triangle(l, tip, ridge, face, lime, bright);
                        m.Triangle(ridge, tip, r, bright, lime, face);
                    }
                }
                // Short, fanning skirts break the hard lower edge of an
                // otherwise vertical tuft, still fading with the same cover.
                for (int k = 0; k < 40; k++)
                {
                    var dir = D((k + R(-.35f, .35f)) * Turn / 40);
                    var root = dir * R(.75f, .93f) - Up * .09f;
                    var tip = dir * R(1.04f, 1.17f) + Side(dir) * R(-.45f, .33f) + Up * R(.25f, 1.19f);
                    Blade(root, tip, Side(dir) * R(.079f, .16f), .14f,
                        C(0x103536), C(0x306b37), Color.Lerp(C(0x548a44), C(0x86b644), R(0, 1)));
                }
                for (int k = 0; k < m.Points.Count; k++)
                {
                    var p = m.Points[k];
                    float r = Mathf.Sqrt(p.x * p.x + p.z * p.z);
                    float u = r - .81f;
                    float reach = u > 0 ? .81f + .19f * u / (.19f + u) : r;
                    float f = r > 0 ? reach / r : 1f;
                    p.x = center.x + p.x * f * radii.x;
                    p.z = center.y + p.z * f * radii.y;
                    m.Points[k] = p;
                    m.UV[k] = new Vector2(p.x, p.z);
                    var c = m.Colors[k];
                    c.a = Mathf.Clamp01((1f - reach) * Mathf.Min(radii.x, radii.y) / .05f);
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
                // Follow the nearest link across overlapping collision discs.
                // Pair-related variation is keyed by distance to the diagonal.
                int seed = Mathf.RoundToInt(Mathf.Abs(at.x + at.z) * 173 + (at.x - at.z) * 83);
                var dir = new Vector3(Mathf.Cos(seed), 0, Mathf.Sin(seed));
                float best = 2.72f;
                bool hasLarger = false;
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
                    if (gap < .16f && other.radius > r + .03f) hasLarger = true;
                }
                int first = mesh.Points.Count;
                int kind = seed % 5 == 0 ? 2 : seed % 3 == 0 ? 1 : 0;
                new JadeWild(mesh, seed + 4851).Wall(at, dir, r, !hasLarger && r > 1.03f, kind);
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
                float span = (extent + 6f + 14.9f) / 10f;
                for (int cell = 0; cell < 2; cell++)
                {
                    var mesh = new LandscapeMesh();
                    for (int n = cell * 5; n < cell * 5 + 5; n++)
                    {
                        var border = outward * across + along * (14.9f - (n + .5f) * span) - Vector3.up * .16f;
                        int id = side * 10 + n;
                        new JadeWild(mesh, 7847 + id * 423).Rim(border, outward, along, span, id);
                    }
                    foreach (var p in mesh.Points)
                        if (Vector3.Dot(p, outward) <= across || Vector3.Dot(p, along) >= 15f)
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
