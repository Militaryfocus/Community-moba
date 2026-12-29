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
            // The lane and the two banks divide the forest along the diagonals.
            // Use the ridge centre, including for rocks on opposite sides of an axis.
            public enum Sector { Exterior, Lotus, Tea, Amber, Basalt }
            public static Sector Region(float x, float z) => x + z < 0
                ? (x < z ? Sector.Lotus : Sector.Tea)
                : (x < z ? Sector.Amber : Sector.Basalt);

            readonly Sector sector;
            public JadeWild(LandscapeMesh mesh, int seed, Sector sector = Sector.Exterior)
            {
                m = mesh;
                rng = new System.Random(seed);
                this.sector = sector;
            }

            float R(float low, float high) => low + (high - low) * (float)rng.NextDouble();
            static Color C(int n) => new Color((n >> 16) / 255f, ((n >> 8) & 255) / 255f, (n & 255) / 255f);
            static Color Tint(Color c, float f) => new Color(c.r * f, c.g * f, c.b * f);
            static Vector3 D(float a) => new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            static Vector3 Side(Vector3 d) => new Vector3(-d.z, 0, d.x);

            // JadePaint uses alpha for diffuse response. Bias a little
            // towards baked colour where adjacent facets belong to the same
            // leaf or worn stone. Reeds replace alpha with their wind mask.
            static Color Wash(Color c, float diffuse)
            {
                float f = .57f + .43f * diffuse;
                return new Color(c.r * f, c.g * f, c.b * f, diffuse);
            }

            // Give both halves of a face the same four corner colours. The
            // adjacent faces pick up the same stain along the shared edge.
            void Patch(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ca, Color cb, Color cc, Color cd)
            {
                m.Triangle(a, b, c, ca, cb, cc);
                m.Triangle(a, c, d, ca, cc, cd);
            }

            // Two shoulders trace an arched blade. The offset along the
            // vein curls its tip without adding vertices to a four-face leaf.
            void Blade(Vector3 foot, Vector3 tip, Vector3 across, float bend, Color shade, Color face, Color lit)
            {
                var joint = Vector3.Lerp(foot, tip, .35f) + Up * (bend * .91f);
                var elbow = Vector3.Lerp(foot, tip, .74f) + Up * (bend * .76f) + across * .28f;
                var l = joint + across;
                var r = joint - across;
                var a = elbow + across * .66f;
                var b = elbow - across * .74f;
                var mid = Color.Lerp(face, lit, .34f);
                m.Triangle(foot, l, r, shade, mid, face);
                Patch(l, a, b, r, mid, lit, mid, face);
                m.Triangle(a, tip, b, lit, lit, mid);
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
                    var width = Side(d) * (r * R(.122f, .232f));
                    var face = Color.Lerp(C(0x195b49), C(0x44784e), t);
                    var lit = Color.Lerp(C(0x337c5c), C(0x87a64c), t);
                    if (r < .39f)
                    {
                        // A single crease is enough for the small plants
                        // tucked between paving stones.
                        var mid = Vector3.Lerp(o, end, .59f) + Up * (r * .14f);
                        Patch(o, mid + width, end, mid - width, baseColor, face, lit, face);
                    }
                    else Blade(o, end, width, r * .24f, baseColor, face, lit);
                }
                if (!flowers) return;
                var petal = sector == Sector.Lotus ? C(0xe07a85) : sector == Sector.Basalt ? C(0x779dcc)
                    : sector == Sector.Tea ? C(0xedd68e) : C(0xeb7846);
                var lip = Color.Lerp(petal, C(0xffefd2), .73f);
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
                        m.Triangle(bud, point + edge, point - edge, C(0xffbe40), petal, lip);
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
                int start=m.Points.Count;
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
                for(int i=start;i<m.Points.Count;i++)
                {
                    float reach=Vector3.Dot(m.Points[i]-foot,axis)/span;
                    m.UV[i]=new Vector2(LeafTag,.48f*Mathf.Clamp01(reach));
                }
            }

            // Outward-facing laminae. The same fracture crosses several
            // strata, then tilts back at a bright mineral lip under the moss.
            void Shelf(Vector3 o, Vector3 axis, float width, float depth, float height, int sides, bool moss, bool pavilion = false)
            {
                var cross = Side(axis);
                var rock = Color.Lerp(C(0x405967), C(0x617772), R(0, 1));
                var cap = moss ? Color.Lerp(C(0x446636), C(0x8c9c4a), R(0, 1)) : C(0x83958c);
                // Keep the walkable margins common to both teams while
                // separating the strata on top of each cliff.
                if (sector == Sector.Basalt)
                {
                    rock = Color.Lerp(rock, C(0x36466d), .73f);
                    cap = Color.Lerp(cap, C(moss ? 0x47827e : 0x7890b4), .66f);
                }
                else if (sector == Sector.Tea)
                {
                    rock = Color.Lerp(rock, C(0xa38861), .67f);
                    cap = Color.Lerp(cap, C(moss ? 0x739c46 : 0xc2b386), .68f);
                }
                else if (sector == Sector.Amber)
                    rock = Color.Lerp(rock, C(0x806454), .48f);
                else if (sector == Sector.Lotus)
                    cap = Color.Lerp(cap, C(moss ? 0x389378 : 0x88aa9e), .55f);
                else
                {
                    // Blue receding ridges and sunlit foreground shelves.
                    float haze = Mathf.Clamp01((Mathf.Max(Mathf.Abs(o.x),Mathf.Abs(o.z))-37f)/9f);
                    rock = Color.Lerp(rock, C(0x486080), haze*.76f);
                    cap = Color.Lerp(cap, C(moss ? 0x376c52 : 0x658473), .57f);
                    cap = Color.Lerp(cap, C(0x7796a4), haze*.84f);
                }
                // Every fifth distant ridge carries a lookout instead of
                // another cliff. Share the four rings and the corner count,
                // including the same jitter samples for the neighbouring trees.
                if (pavilion) height = 5.13f + .56f * height;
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
                    if (pavilion)
                    {
                        float angle = i * Turn / sides;
                        rim[i] = (axis * Mathf.Cos(angle) + cross * Mathf.Sin(angle))
                            * (i % 2 == 0 ? 3.34f : 2.37f);
                    }
                    previous[i] = o + (rim[i] - Up * rim[i].y) * (pavilion ? .91f : 1.04f);
                }
                // Let a vein of moss or warm limestone run down a whole
                // outcrop. The lower courses sit in blue-green reflected light.
                var baseTone = new Color[sides];
                var capTone = new Color[sides];
                var stain = new float[sides];
                for (int i = 0; i < sides; i++)
                {
                    float wave = Mathf.Sin(2.4f * rim[i].x + 1.7f * rim[i].z + o.x - .73f * o.z);
                    stain[i] = Mathf.Clamp01(.46f + .32f * wave + R(-.14f, .14f));
                    baseTone[i] = Wash(Color.Lerp(C(0x142a37), C(0x2a4740), stain[i]), .55f);
                }
                var seam = C(sector == Sector.Basalt ? 0x94bde5 :
                    sector == Sector.Lotus ? 0x7cc9ae : 0xe7bd85);
                for (int layer = 0; layer < 4; layer++)
                {
                    // The lower bevel of these small spurs lies inside
                    // the solid skirt of the wall.
                    if (sides == 5 && layer == 0) continue;
                    float y = layer == 0 ? .37f : layer == 1 ? .53f : layer == 2 ? .86f : 1f;
                    float s = layer == 0 ? .78f : layer == 1 ? 1f : layer == 2 ? .92f : .69f;
                    Color above = layer == 0 ? Tint(rock, .58f) : layer == 1 ? Tint(rock, 1.12f) :
                        layer == 2 ? Tint(rock, .87f) : Color.Lerp(cap, C(0xbcd3b3), moss ? .17f : .41f);
                    for (int i = 0; i < sides; i++)
                    {
                        float mottling = stain[i] * (moss ? .62f : .19f) * y;
                        float relief = layer == 3 ? 0 : R(-.048f, .048f);
                        current[i] = o + rim[i] * s + (Up * height + lean) * (y + relief);
                        var hue = Color.Lerp(above, C(0x63814d), mottling);
                        // Broken warm bevels face the same morning key as
                        // the baked ground shadows. The strata below stay cool.
                        float key = Mathf.Clamp01(.49f + .43f*rim[i].x - .62f*rim[i].z);
                        if (layer == 1)
                            hue = Color.Lerp(hue, seam, .12f + .47f * stain[i] * key);
                        else if (layer == 2)
                            hue = Tint(hue, .71f + .21f * key);
                        else if (layer == 3)
                        {
                            float warmth = sector == Sector.Exterior ? .19f : .41f;
                            hue = Color.Lerp(hue, C(0xffde9d), warmth * key);
                        }
                        capTone[i] = Wash(Tint(hue, .66f + .33f * stain[i] + .27f * key), .71f);
                        if (pavilion)
                        {
                            // Stone drum, amber gallery, swept eave, dark
                            // slate roof. Four lifted corners silhouette the
                            // roof against the trees, well behind the boundary.
                            bool post = i % 2 == 0;
                            float reach = layer < 2 ? .48f : layer == 2 ? 1f : .32f;
                            float rise = layer == 0 ? .52f : layer == 1 ? .74f :
                                layer == 2 ? (post ? .78f : .70f) : .93f;
                            current[i] = o + rim[i] * reach + Up * (height * rise);
                            var tone = layer < 2 ? C(post ? 0x533e3a : 0xffc583) :
                                layer == 2 ? C(post ? 0xb79059 : 0x466167) :
                                C(post ? 0x578890 : 0x22334b);
                            capTone[i] = Wash(tone, .49f);
                        }
                    }
                    for (int i = 0; i < sides; i++)
                    {
                        int j = (i + 1) % sides;
                        Patch(previous[j], previous[i], current[i], current[j],
                            baseTone[j], baseTone[i], capTone[i], capTone[j]);
                    }
                    var temp = previous;
                    previous = current;
                    current = temp;
                    var tempTone = baseTone;
                    baseTone = capTone;
                    capTone = tempTone;
                }
                var peak = pavilion ? o + Up * (height * 1.23f) : o + Up * (height * 1.02f) + lean;
                if (pavilion) cap = C(0xffd692);
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    if (sector == Sector.Exterior && moss && !pavilion)
                    {
                        // Lichen collects in shallow, uneven seams. Split
                        // the lip once and reuse the side vertices at the rim.
                        var a = Vector3.Lerp(peak, previous[i], .67f + .25f * stain[i]);
                        var b = Vector3.Lerp(peak, previous[j], .67f + .25f * stain[j]);
                        var green = Wash(C(0x305652), .54f);
                        var ash = Wash(C(0x8caa63), .61f);
                        var left = Color.Lerp(green, ash, stain[i]);
                        var right = Color.Lerp(green, ash, stain[j]);
                        m.Triangle(peak, b, a, Wash(cap, .68f), right, left);
                        Patch(a, b, previous[j], previous[i], left, right, baseTone[j], baseTone[i]);
                    }
                    else m.Triangle(peak, previous[j], previous[i], Wash(cap, .68f), baseTone[j], baseTone[i]);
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
                int first=m.Points.Count;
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
                // Only outer twigs move. The same displacement applies to
                // repeated corners and both segments of each branch.
                if(sides>4)return;
                var axis=c-a;
                float norm=Mathf.Max(.0001f,axis.sqrMagnitude);
                for(int i=first;i<m.Points.Count;i++)
                {
                    float along=Mathf.Clamp01(Vector3.Dot(m.Points[i]-a,axis)/norm);
                    m.UV[i]=new Vector2(LeafTag,.24f*along*along);
                }
            }

            // JadePaint has no UV textures. Reserve a tag beyond the map
            // extents for flexible leaflets, with the bend weight in y.
            const float LeafTag = 128f;
            void FoldedLeaf(Vector3 root,Vector3 left,Vector3 tip,Vector3 right,
                Color baseDye,Color a,Color end,Color b,float arch)
            {
                var vein=(left+right)*.5f+Up*arch;
                var light=Color.Lerp(baseDye,end,.72f);
                var cool=Color.Lerp(b,baseDye,.26f);
                int start=m.Points.Count;
                m.Triangle(root,left,vein,baseDye,a,light);
                m.Triangle(vein,left,tip,light,a,end);
                m.Triangle(root,vein,right,baseDye,b,cool);
                m.Triangle(vein,tip,right,b,end,cool);
                // Repeated corners get identical wind weights to keep both
                // sides of the rib closed, and roots stay on the bough.
                for(int i=start;i<m.Points.Count;i++)
                {
                    var p=m.Points[i];
                    m.UV[i]=new Vector2(LeafTag,p==root?0f:p==tip?1f:.46f);
                }
            }

            // The broad canopy carries the mass of the tree. Each lobe
            // rolls down at its edge, with a folded leaflet catching the sun
            // above it. Shared colour at the seams keeps the crown continuous.
            const int Apricot = 3;
            void Cloud(Vector3 o, Vector3 d, float size, int kind, float light)
            {
                // Continue the colour and habit of each grove beyond the
                // playable rim. Basalt's inner ledges stay bare.
                var bank = sector == Sector.Exterior ? Region(o.x, o.z) : sector;
                bool fir = bank == Sector.Basalt;
                bool amber = bank == Sector.Amber;
                bool willow = bank == Sector.Lotus;
                bool tea = bank == Sector.Tea;
                float tint = R(0, 1);
                var shade = Wash(C(0x102e39), .38f);
                var core = Wash(Tint(Color.Lerp(C(0x104047), C(0x235446), tint), light), .34f);
                var face = Wash(Tint(kind == 1 ? C(0x538755) :
                    Color.Lerp(C(0x16695f), C(0x34845a), tint), light), .38f);
                var rim = Wash(Tint(kind == 1 ? C(0xc8d67b) :
                    Color.Lerp(C(0x66c7a6), C(0xa6c96a), tint), light), .48f);
                // Keep the camp's flowering apricots recognisable on
                // either bank, even when the canopy inherits its local shape.
                if (kind == Apricot)
                {
                    shade = Wash(C(0x3c3345), .38f);
                    core = Wash(C(0x854953), .34f);
                    face = Wash(Tint(Color.Lerp(C(0xd9685e), C(0xf49c66), tint), light), .38f);
                    rim = Wash(Tint(C(0xffe6a1), light), .48f);
                }
                else if (amber && (kind != 0 || light > .92f))
                {
                    shade = Wash(C(0x482f39), .38f);
                    core = Wash(C(0x89382a), .38f);
                    face = Wash(Tint(Color.Lerp(C(0xc34a2c), C(0xf4af44), tint), light), .42f);
                    rim = Wash(Tint(C(0xffdf8f), light), .48f);
                }
                else if (willow)
                {
                    face = Wash(Tint(Color.Lerp(C(0x08766b), C(0x4ca972), tint), light), .40f);
                    rim = Wash(Tint(C(0xbde69a), light), .45f);
                }
                else if (tea)
                {
                    core = Wash(C(0x284432), .34f);
                    face = Wash(Tint(Color.Lerp(C(0x33684a), C(0x8eaa40), tint), light), .42f);
                    rim = Wash(Tint(C(0xd0df75), light), .48f);
                }
                else if (fir)
                {
                    shade = Wash(C(0x13253a), .38f);
                    core = Wash(C(0x204461), .34f);
                    face = Wash(Tint(Color.Lerp(C(0x287782), C(0x589cc3), tint), light), .40f);
                    rim = Wash(Tint(C(0xb5e1d4), light), .45f);
                }
                var side = Side(d);
                var foot = o - Up * (size * .30f);
                var apex = o + (Up * R(.38f, .53f) - d * .14f + side * R(-.18f, .18f)) * size;
                float width = R(.60f, .97f);
                // Low terraces on the tea banks, broken stars in the
                // amber grove and rounded crowns over the lotus pools.
                if (tea)
                {
                    apex.y=o.y+(apex.y-o.y)*.71f;
                    width=1.09f;
                }
                if (willow) width = Mathf.Lerp(width, 1f, .77f);
                if (fir)
                {
                    apex.y += .31f * size;
                    width *= .89f;
                }
                float phase = R(0, Turn);
                const int sides = 6;
                var edge = new Vector3[sides];
                var upper = new Vector3[sides];
                var lip = new Color[sides];
                var shoulder = new Color[sides];
                for (int k = 0; k < sides; k++)
                {
                    float angle = phase + Turn * k / sides + R(-.13f, .13f);
                    var lobe = side * Mathf.Cos(angle) - d * (Mathf.Sin(angle) * width);
                    float roll = Mathf.Sin(2 * angle + phase);
                    float notch = amber ? (k % 2 == 0 ? .19f : -.21f) : 0f;
                    edge[k] = o + (lobe * (.89f + roll * .109f + notch) + Up * R(-.15f, .08f)) * size;
                    upper[k] = o + (lobe * (.61f + roll * .088f) + Up * R(.16f, .33f)) * size;
                    if (fir)
                    {
                        edge[k].y -= size * .14f;
                        upper[k] = Vector3.Lerp(upper[k], apex, .36f);
                    }
                    else if (tea)
                    {
                        upper[k] += lobe * (.185f * size);
                        upper[k].y = Mathf.Lerp(upper[k].y, apex.y, .52f);
                    }
                    else if (willow)
                        edge[k].y -= size * (.08f + .13f * roll);
                    float sun = Mathf.Clamp01(.49f + .38f * lobe.x - .44f * lobe.z + .08f * roll);
                    lip[k] = Color.Lerp(shade, core, .46f + sun * .52f);
                    shoulder[k] = Color.Lerp(core, face, .46f + sun * .52f);
                }
                var top = Color.Lerp(face, rim, .51f);
                for (int k = 0; k < sides; k++)
                {
                    int j = (k + 1) % sides;
                    m.Triangle(foot, edge[k], edge[j], shade, lip[k], lip[j]);
                    Patch(edge[j], edge[k], upper[k], upper[j], lip[j], lip[k], shoulder[k], shoulder[j]);
                    m.Triangle(apex, upper[j], upper[k], top, shoulder[j], shoulder[k]);

                    // Two staggered leaflets curl round the outer edge.
                    // Give each vein a glint on one side and cool reflected
                    // light on the other, following the direction of the sun.
                    for (int leaf = 0; leaf < 2; leaf++)
                    {
                        float u = leaf * .48f + R(.11f, .40f);
                        var origin = Vector3.Lerp(upper[k], upper[j], u);
                        var center = Vector3.Lerp(edge[k], edge[j], u);
                        var radial = (center - o).normalized;
                        var across = Side(radial);
                        var tip = center + (radial * R(.15f, .36f) + across * R(-.17f, .19f)
                            + Up * R(-.117f, .155f)) * size;
                        // Cascade paired leaves over the bank. Retain the
                        // bright shoulder even on the longest drooping frond.
                        if (willow)
                        {
                            tip -= Up * (size * (leaf == 0 ? .55f + .23f * tint : .19f));
                            tip += across * (size * .14f * Mathf.Cos(phase + k));
                        }
                        else if (fir) tip += (radial * .15f - Up * (leaf == 0 ? .32f : .11f)) * size;
                        else if (tea)
                        {
                            tip.y = Mathf.Lerp(tip.y, origin.y, .69f);
                            tip += radial * (size * .10f);
                        }
                        else if (amber && k % 2 == leaf)
                            tip += (radial * .27f + Up * .08f) * size;
                        var elbow = Vector3.Lerp(origin, tip, R(.44f, .69f)) + Up * (size * .109f);
                        if (willow) elbow += (Up + radial) * (size * .12f);
                        var span = across * (size * R(.099f, .179f));
                        span *= fir ? .61f : tea ? 1.48f : willow ? .83f : 1.13f;
                        var sun = Color.Lerp(face, rim, R(.35f, .78f));
                        // Alternate a high and a low fold. The shorter leaf
                        // turns towards the sky and shows its pale underside.
                        var low = Color.Lerp(shoulder[j], lip[j], .19f);
                        FoldedLeaf(origin, elbow + span, tip, elbow - span, shoulder[k],
                            leaf == 0 ? face : top, sun, low, (leaf == 0 ? .077f : -.038f) * size);
                        if (leaf == 0 && k % 2 == 0 && (size < 2f || fir))
                        {
                            // A forked spray in the gaps. Both offshoots
                            // start at the shoulder, clear of the moving tips.
                            for (int sign = -1; sign <= 1; sign += 2)
                            {
                                var fork = across * (sign * (tea ? .38f : .25f));
                                var ray = radial * (fir ? .73f : .54f) + fork;
                                float drop = willow ? .64f + .13f * sign : fir ? .38f : tea ? -.031f : .08f;
                                var point = origin + (ray - Up * drop) * size;
                                var joint = Vector3.Lerp(origin, point, .53f) + Up * (size * .13f);
                                var winglet = Side(ray) * (size * (fir ? .084f : .15f));
                                Patch(origin, joint + winglet, point, joint - winglet, shoulder[k], face, sun, low);
                            }
                        }
                    }
                    var axis = (upper[k] - o).normalized;
                    var start = Vector3.Lerp(apex, upper[k], .29f);
                    var bud = upper[k] + (axis * R(.18f, .36f) + Up * R(.088f, .18f)) * size;
                    if (fir)
                        bud = Vector3.Lerp(bud, apex, .27f) + Up * (size * .12f);
                    if (tea) bud.y = Mathf.Lerp(bud.y, apex.y, .59f);
                    var blade = Vector3.Lerp(start, bud, .59f) + Up * (size * (tea ? .059f : .115f));
                    var wing = Side(axis) * (size * R(.122f, .205f) * (tea ? 1.26f : fir ? .67f : 1f));
                    var glint = Color.Lerp(face, rim, R(.56f, .94f));
                    FoldedLeaf(start, blade + wing, bud, blade - wing, face, top, glint, shoulder[j], .075f * size);
                    if (k % 2 == 0)
                    {
                        var root = Vector3.Lerp(apex, upper[k], .10f);
                        var flick = root + (axis * .34f + Up * .123f) * size - wing * 1.31f;
                        var budBase = Vector3.Lerp(root, flick, .57f);
                        Patch(root, budBase + wing * .61f, flick, budBase - wing * .52f,
                            face, glint, top, shoulder[k]);
                    }
                    else
                    {
                        // A small backlit sprig crosses the larger leaf at
                        // an angle. Vary the length with the crown itself.
                        var flick = blade + wing * (1.25f + tint) + axis * (size * .105f);
                        var mid = Vector3.Lerp(blade, flick, .56f) + Up * (size * .058f);
                        var span = axis * (size * .073f);
                        Patch(blade, mid + span, flick, mid - span, face, top, rim, shoulder[j]);
                    }
                    if ((kind == 2 || kind == Apricot) && k % 4 == 0)
                    {
                        // Five cupped petals, each with a soft peach throat
                        // and an ivory outer lip. Small blooms read in groups.
                        float bloom = size * R(.146f, .192f);
                        var heart = blade + Up * (bloom * .08f);
                        var pollen = Wash(C(0xf4a552), .34f);
                        var rose = Wash(willow ? C(0xed7d9a) : fir ? C(0x8ca6c8) :
                            Color.Lerp(C(0xe87374), C(0xffbb5c), tint), .34f);
                        var ivory = Wash(C(0xffdfb1), .34f);
                        for (int petal = 0; petal < 5; petal++)
                        {
                            var ray = D(phase + petal * Turn / 5);
                            var tip = heart + (ray + Up * .39f) * bloom;
                            var joint = heart + (ray * .64f + Up * .25f) * bloom;
                            var arc = Side(ray) * (bloom * .41f);
                            Patch(heart, joint + arc, tip, joint - arc, pollen, rose, ivory, rose);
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
                    if (m.UV[i].x < 95f) m.UV[i] = new Vector2(p.x, p.z);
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
                            m.Quad(previous[j], previous[l], ring[l], ring[j],
                                Wash(Tint(hue, glow), .69f), Wash(hue, .69f));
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
            public void Join(Vector3 o, float r, Vector3 delta, float other, bool parapet)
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
                if (parapet)
                {
                    Parapet(o, stop, axis, Mathf.Min(.87f, r*.73f), width,
                        Mathf.Min(r * 1.12f, 1.64f), Mathf.Min(height * 1.12f, 1.64f), false);
                    return;
                }
                // A broken granite escarpment beneath the roots, with strata
                // that continue through the full overlap of the two rocks.
                var mid = o + axis * (r * .26f);
                float first = .76f * r;
                // Carry the rock colour through the shared saddle so it
                // reads as solid stone, never a green shortcut between spurs.
                bool basalt = sector == Sector.Basalt;
                var crown = C(basalt ? 0x435373 : 0x657445);
                var scarp = C(basalt ? 0x284162 : 0x5c716e);
                var crest = C(basalt ? 0x6a8da4 : 0x8e9b7a);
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
                    m.Quad(w, x, z, y, scarp, C(basalt ? 0x849fb2 : 0xa2ac90));
                    m.Quad(y, z, s > 0 ? stop + Up * (.86f * height) : mid + Up * (.93f * height),
                        s > 0 ? mid + Up * (.93f * height) : stop + Up * (.86f * height),
                        crest, crown);
                }
            }

            // Art direction for the two approaches to the EXP pool. Use the
            // ridge centre in team-independent coordinates, never a list index.
            public enum Grove { None, Fork, Camp, Shrine }

            public static Grove District(float across, float along)
            {
                if (along > -10f || across > 26f) return Grove.None;
                if (along > -19f) return Grove.Fork;
                return along > -30f ? Grove.Camp : Grove.Shrine;
            }

            // Fluted basalt, built from the same vertex paint as the foot.
            // The flat fractured tips step back towards the lower river bend.
            void Columns(Vector3 o, Vector3 d, float r, float high, bool leader)
            {
                var axis = Side(d);
                var ink = Wash(C(0x182338), .50f);
                var slate = Wash(C(0x465678), .62f);
                var lip = Wash(C(0x94bfd6), .59f);
                var plane = Wash(C(0x5d8198), .59f);
                var mineral = Wash(C(0x91d1c1), .63f);
                for (int j = -1; j <= 1; j++)
                {
                    float h = high * (j == 0 ? (leader ? 1.68f : 1.26f) : j < 0 ? 1.11f : .89f);
                    float width = r * (j == 0 ? .43f : .30f);
                    var foot = o + axis * (r * .54f * j) - Vector3.forward * (r * .20f);
                    var peak = foot + Up * h + d * (.08f * r);
                    Vector3 Rib(int k) => D(k % 6 * (Turn / 6) + .21f + .27f * j)
                        * (width * (k % 3 == 1 ? .78f : 1f));
                    for (int k = 0; k < 6; k++)
                    {
                        var a = Rib(k); var b = Rib(k + 1);
                        var u = peak + a + Up * (.22f * a.x);
                        var v = peak + b + Up * (.22f * b.x);
                        var p = Vector3.Lerp(u, peak, .13f) + Up * (.14f * width);
                        var q = Vector3.Lerp(v, peak, .13f) + Up * (.14f * width);
                        // A narrow mineral bed winds around each column.
                        // Both faces sharing the corner use the same slope.
                        float Bed(Vector3 rib) => .72f + (.13f * rib.x - .10f * rib.z) / width;
                        var s = Vector3.Lerp(foot + a, u, Bed(a));
                        var t = Vector3.Lerp(foot + b, v, Bed(b));
                        var vein = Vector3.Lerp(s, u, k % 2 == 0 ? .12f : .23f);
                        var end = Vector3.Lerp(t, v, k % 2 == 0 ? .23f : .12f);
                        var face = k % 2 == 0 ? plane : slate;
                        m.Quad(foot + b, foot + a, s, t, ink, face);
                        m.Quad(t, s, vein, end, slate, k % 3 == 0 ? mineral : plane);
                        m.Quad(end, vein, u, v, ink, face);
                        m.Quad(v, u, p, q, face, lip);
                        var crest = peak + (Up * .39f + d * .24f) * width;
                        m.Triangle(crest, q, p, k % 2 == 0 ? lip : plane, plane, slate);
                    }
                }
                Fern(o + Up * high, d, r * .70f, .73f * high, .86f);
            }

            // Layered concave petals gathered around a small pollen cup.
            // A broad leaf cushion keeps the petals attached to the near ledge.
            void Lotus(Vector3 heart, float r)
            {
                var throat = Wash(C(0xc45473), .34f);
                var petal = Wash(C(0xf49caa), .38f);
                var tip = Wash(C(0xffecd4), .42f);
                var gold = Wash(C(0xf8c458), .37f);
                for (int k = 0; k < 12; k++)
                {
                    var d = D(k * Turn / 12);
                    var axis = Side(d);
                    bool inner = (k & 1) != 0;
                    var end = heart + r * (d * (inner ? .54f : 1f) + Up * (inner ? .79f : .44f));
                    var vein = Vector3.Lerp(heart, end, .59f) - Up * (.05f * r);
                    var wing = axis * ((inner ? .21f : .29f) * r);
                    var lip = vein + Up * (r * .15f);
                    Patch(heart, lip + wing, vein, lip - wing, throat, petal, throat, petal);
                    Patch(vein, lip + wing, end, lip - wing, throat, petal, tip, petal);
                    m.Triangle(heart + Up * (.51f * r), heart + (d + axis * .30f) * (.28f * r),
                        heart + (d - axis * .30f) * (.28f * r), gold, petal, gold);
                }
            }

            // Split the foot into tilted beds with a recessed seam, a light
            // chipped edge and a darker return. Keep the lowermost footprint.
            void Ledge(Vector3 o, Vector3[] feet, Vector3[] rim, Color[] tones, Color baseRock)
            {
                var seam = Wash(C(0x223b44), .52f);
                var edge = Wash(C(0xabb49b), .56f);
                Vector3 Bed(int k, float height, float inset)
                {
                    var point = Vector3.Lerp(feet[k], rim[k], height);
                    return Vector3.Lerp(point, o + Up * (point.y - o.y), inset);
                }
                for (int i = 0; i < rim.Length; i++)
                {
                    int j = (i + 1) % rim.Length;
                    var a = Bed(i, .46f, .10f);
                    var b = Bed(j, .46f, .10f);
                    var p = Bed(i, .66f, i % 4 == 0 ? .11f : .035f);
                    var q = Bed(j, .66f, j % 4 == 0 ? .11f : .035f);
                    var light = Color.Lerp(tones[i], edge, R(.31f, .87f));
                    m.Quad(feet[j], feet[i], a, b, baseRock, tones[i]);
                    m.Quad(b, a, p, q, seam, baseRock);
                    Patch(q, p, rim[i], rim[j], light, light, tones[i], tones[j]);
                }
            }

            // Low, spreading trees. Grow the tallest bough on the near side
            // so that it can arch up without hiding the far bank. Independent
            // side branches carry the lower tiers rather than a single dome.
            void Orchard(Vector3 o, Vector3 d, float r, float high, bool leader, Grove grove)
            {
                float twist = R(0, 1) < .5f ? -1f : 1f;
                var wind = (Vector3.right * twist - Vector3.forward * .42f).normalized;
                var root = o - wind * (.23f * r) + Up * (high * .74f);
                var joint = o + wind * (.18f * r) + Up * high;
                var top = o - Vector3.forward * (.27f * r) + Up * (high + r * (leader ? .76f : .43f));
                Bough(root, joint, top, r * .225f, 7);
                for (int k = 0; k < 3; k++)
                {
                    var reach = D(k * Turn / 3 + twist * .62f);
                    var heel = o + reach * (.91f * r);
                    Root(joint, root + (reach * .68f + Up * .39f) * r,
                        heel - Side(reach) * (.28f * r) + Up * (high * .57f),
                        heel, r * R(.16f, .27f), .12f, 5);
                }
                int kind = grove == Grove.Camp ? Apricot : grove == Grove.Fork ? 1 : 2;
                int tiers = leader ? 5 : 3;
                float phase = R(0, Turn);
                for (int k = 0; k < tiers; k++)
                {
                    var reach = D(phase + k * 2.4f);
                    float t = (k + .5f) / tiers;
                    var end = Vector3.Lerp(joint, top, t) + reach * (r * (.70f - .22f * t));
                    var fork = Vector3.Lerp(joint, top, t * .56f);
                    Bough(fork, Vector3.Lerp(fork, end, .59f) - Up * (.09f * r), end, .082f * r, 4);
                    int leaf = k == tiers - 1 ? kind : k == 0 ? 2 : 0;
                    Cloud(end, reach, r * R(.46f, .61f), leaf, .81f + .21f * t);
                }
                Cloud(top, wind, r * (leader ? .71f : .55f), leader ? kind : 0, 1.07f);
                var shelf = o - d * (.61f * r) + Up * (high * .71f);
                Fern(shelf, -d, r * .49f, .61f * high, .94f);
                Fern(shelf, (Side(d) - d).normalized, r * .36f, .47f * high, .82f);
            }

            // At the narrow bend also protect ground-level range cues.
            // Fold overhanging branches and shelves back towards the ridge,
            // leaving the ledge at the collision boundary untouched.
            void TrimOverhang(int first, Vector3 o, float r)
            {
                for (int i = first; i < m.Points.Count; i++)
                {
                    var p = m.Points[i];
                    var projected = new Vector3(p.x - o.x, 0, p.z - o.z + .66f * p.y);
                    float excess = projected.magnitude - .78f * r;
                    if (excess > 0)
                        m.Points[i] = p - projected.normalized * (.85f * excess);
                }
            }

            // Whole landscape batches keep their original material. Mark
            // only the folded light wells and waterfall ribbons in UV0.
            void TagDistrict(int start, int tag, float gain)
            {
                for (int i = start; i < m.Points.Count; ++i)
                    m.UV[i] = new Vector2(tag, tag == 96 ? gain : m.Points[i].y);
            }

            void SunTablet(Vector3 o, float r, float h)
            {
                var center = o - Vector3.forward * (.54f * r);
                Vector3 Edge(int index, float width, float level)
                    => center + D((index + .5f) * Turn / 6) * (width * r)
                       + Up * (level * h) + Vector3.right * (level * .075f * r);
                var slate = C(0x513642);
                var gild = C(0xe4ac52);
                void Tier(float baseWidth, float lip, float low, float high, Color c, Color tint)
                {
                    for (int j = 0; j < 6; j++)
                        Patch(Edge(j, baseWidth, low), Edge(j+1, baseWidth, low),
                            Edge(j+1, lip, high), Edge(j, lip, high),
                            c, c, Tint(tint, .87f), tint);
                }
                Tier(.31f, .233f, .04f, 1.24f, slate, C(0xb8674d));
                Tier(.27f, .27f, 1.11f, 1.22f, C(0x723e2a), gild);
                int start = m.Points.Count;
                Tier(.21f, .19f, 1.22f, 1.55f, C(0xa73519), C(0xffcb58));
                TagDistrict(start, 96, 1);
                Tier(.32f, .185f, 1.55f, 1.67f, slate, gild);
                Tier(.185f, .03f, 1.67f, 1.86f, C(0x4d2633), C(0xc98944));
                for (int j = 0; j < 6; j++)
                {
                    var a = Edge(j, .212f, 1.21f);
                    var b = Edge(j, .193f, 1.57f);
                    var d = D((j+2)*Turn/6) * (.026f*r);
                    Patch(a-d,a+d,b+d,b-d,slate,slate,gild,slate);
                    m.Triangle(Edge(j,.031f,1.86f), Edge(j+1,.031f,1.86f),
                        Edge(j,0,1.94f), gild, gild, C(0xffdf8b));
                }
            }

            void SpringFall(Vector3 o, float r, float h)
            {
                var along = Vector3.right * r;
                var face = Vector3.forward * r;
                // The crest curls over the front ledge into a sheet which
                // splits into six pale threads across a second shelf.
                for (int j = 0; j < 6; j++)
                {
                    float d = (j-2.5f)*.104f;
                    var width = along * (j%3 == 0 ? .032f : .053f);
                    Vector3 Bend(float f, float y)
                        => o - face*f + along*(d + .063f*f) + Up*(h*y);
                    var last = Bend(.255f, 1.09f);
                    var col = C(0x365364);
                    int start = m.Points.Count;
                    for (int i = 0; i < 7; ++i)
                    {
                        float t = (i+1)/7f;
                        var at = Bend(.29f + .64f*t, 1.139f - 1.067f*t*t);
                        var next = Color.Lerp(C(0x138494), C(0xa6f1db),
                            .48f+.34f*Mathf.Sin(2.1f*j+i)+.18f*t);
                        Patch(last-width,last+width,at+width,at-width,col,col,next,next);
                        last=at;
                        col=next;
                    }
                    TagDistrict(start, 97, 0);
                    var wave=last-face*.051f+Up*.04f;
                    m.Triangle(last-width*1.6f,last+width*1.6f,wave,
                        C(0x4bacbf),C(0xe6fff2),C(0xe6fff2));
                }
                for (int j = -1; j <= 1; j+=2)
                {
                    var heart=o+along*(j*.44f)-face*.61f+Up*(h*.87f);
                    for(int i=0; i<7; ++i)
                    {
                        var petal=D(i*Turn/7);
                        Blade(heart,heart+petal*(.223f*r)+Up*(.14f*h),
                            Side(petal)*(.09f*r), .115f*h,
                            C(0xffbf55), C(0xf45467), C(0xffc7aa));
                    }
                }
            }

            public void Wall(Vector3 o, Vector3 d, float radius, bool leader, int links, Grove grove)
            {
                int firstStone = m.Points.Count;
                var side = Side(d);
                var granite = C(sector == Sector.Basalt ? 0x4a5573 :
                    sector == Sector.Tea ? 0x8e8260 : sector == Sector.Amber ? 0x816451 : 0x556967);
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
                    rim[k] = Polar(o, radius * R(.63f,.91f), a + R(-.12f,.12f), Mathf.Max(.21f, h));
                    // The tiled ground is at -.055 m. Every low edge must cross
                    // it, even where an eroded slab merges with the next one.
                    if (feet[k].y >= -.055f || rim[k].y <= -.055f)
                        throw new BuildFailedException("Disconnected Jade ledge at " + o);
                }
                var peak = o + Up * (.57f * radius);
                var tones = new Color[n];
                for (int k = 0; k < n; k++)
                {
                    float mix = .48f + .30f * Mathf.Cos(2.6f * rim[k].x - rim[k].z) + R(-.11f, .11f);
                    tones[k] = Wash(Color.Lerp(granite, moss, mix), .58f);
                }
                var baseRock = Wash(Tint(shale, .77f), .55f);
                Ledge(o, feet, rim, tones, baseRock);
                for (int k = 0; k < n; k++)
                {
                    int j = (k + 1) % n;
                    m.Triangle(peak, rim[j], rim[k], Wash(granite, .58f), tones[j], tones[k]);
                }
                int start = m.Points.Count;
                float high = Mathf.Min(radius * R(.74f,.99f), 1.48f);
                bool wall = grove == Grove.Shrine;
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
                if (sector == Sector.Basalt)
                    Columns(o, d, radius, high, leader);
                else if (sector == Sector.Tea)
                {
                    // Low limestone courses rise in steps, with a clipped hedge
                    // following each exposed rim rather than a single tall tree.
                    int steps = leader ? 3 : 2;
                    for (int k = 0; k < steps; k++)
                    {
                        var at = o + Vector3.forward * ((k - 1.4f) * .39f * radius);
                        float y = high * (.96f + .22f * k);
                        Shelf(at, Vector3.right, radius * (.88f - .14f * k), radius * .40f, y, 7, false);
                        for (int l = -1; l <= 1; l += 2)
                        {
                            var bud = at + Up * y + Vector3.right * (radius * l * .34f);
                            Cloud(bud, Vector3.forward, radius * (.46f - .04f * k), 1, .83f + k * .10f);
                        }
                    }
                }
                else if (grove != Grove.None && !wall)
                    Orchard(o, d, radius, high, leader, grove);
                else if (wall)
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
                    if (grove == Grove.Shrine)
                    {
                        // Leave the central gilded keystone visible between
                        // two stands of flowering trees at the water's edge.
                        if (!leader) Orchard(o, d, radius, height, false, grove);
                        else Cloud(o - bank * (.72f * radius) + Up * (.80f * height), d, radius * .53f, 2, 1f);
                    }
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
                        radius * .74f, .51f, 10);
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
                    int kind = R(0, 1) < .24f ? 2 : 0;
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
                if (sector == Sector.Lotus && leader)
                {
                    var pad = o - Vector3.forward * (.84f * radius) + Up * (.66f * high);
                    Cloud(pad, Vector3.forward, .47f * radius, 0, .92f);
                    Lotus(pad + Up * (.23f * radius), .38f * radius);
                }
                bool autumn = sector == Sector.Amber || sector == Sector.Lotus;
                for (int i = firstStone; i < m.Points.Count; ++i)
                {
                    var c = m.Colors[i];
                    bool leaf = m.UV[i].x == LeafTag || c.g > c.r * 1.12f;
                    // Keep the baked diffuse channel; the wind mask and
                    // geometry of an obstacle stay identical in all light.
                    if (autumn && leaf)
                        m.Colors[i] = new Color(c.r*.43f+c.g*.92f,c.g*.91f,c.b*.63f,c.a);
                    else if (autumn)
                        m.Colors[i] = new Color(c.r*1.22f,c.g*.81f,c.b*.79f,c.a);
                    else
                        m.Colors[i] = new Color(c.r*.79f,c.g*1.05f,c.b*1.09f+c.g*.10f,c.a);
                }
                if (leader && autumn) SunTablet(o, radius, high);
                else if (leader) SpringFall(o, radius, high);
                if (grove == Grove.Fork || sector == Sector.Basalt || sector == Sector.Tea)
                    TrimOverhang(start, o, radius);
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
                bool pavilion = index % 5 == 2;
                Shelf(back, along, span * .82f, 3.13f, height * 1.58f, 8, false, pavilion);
                Shelf(border + outward * 10.84f, along, span, 4.43f, R(4.08f, 9.48f), 7, index % 3 == 0);
                int palette = index % 7 == 3 ? 2 : index % 3 == 0 ? 1 : 0;
                var pineRoot = pavilion ? front + along * (span * .39f) : back;
                Pine(pineRoot + Up * ((pavilion ? .57f : 1.31f) * height), along, R(2.36f, 3.68f), R(2.86f, 4.97f), palette);
                // Lower crowns overlap the face of the next ledge so the
                // high trees and the strip of foliage read as one forest.
                var stand = front + along * (span * R(.16f, .42f)) + Up * (height * .85f);
                Cloud(stand, along, R(1.67f, 2.45f), 0, .71f);
                Cloud(stand + Up * .70f - along * .67f, -outward, R(1.32f, 1.88f), palette, .97f);
                for (int i = 0; i < 2; i++)
                {
                    var at = front + along * (i == 0 ? -1.63f : .74f) - outward * R(1.02f, 1.81f);
                    Cloud(at + Up * (height * R(.70f, 1.06f)), -outward, R(1.06f, 1.81f), i, R(.78f, 1f));
                    Rosette(at - .43f * outward + Up * (height * .78f), R(.85f, 1.18f), 7, index % 4 == 0);
                }
                // Serrated ferns break the hard lower edge of the outer
                // escarpment without borrowing any of the lane's width.
                var crown = front - outward * 1.22f + Up * (height * .87f);
                Fern(crown, (along * R(-.96f, .85f) - outward).normalized,
                    R(1.18f, 1.81f), height * R(.39f, .73f), .89f);
                // Climbing ivy crosses the ledge seams and hangs down in
                // pairs. Only decorate the visible faces of the outer rim.
                if (outward.z >= 0)
                {
                    var anchor = front + along * R(-1.26f, 1.26f) - outward * .93f + Up * (height * .81f);
                    float drift = R(-.67f, .67f);
                    var vine = anchor;
                    var stem = along * .028f;
                    var green = Wash(C(0x306444), .53f);
                    var lime = Wash(C(0x91ae54), .53f);
                    for (int j = 1; j <= 4; j++)
                    {
                        float t = j * .25f;
                        var next = anchor - outward * (1.52f * t * (2f - t))
                            + along * (drift * t) - Up * (height * .71f * t * t);
                        m.Quad(vine - stem, vine + stem, next + stem, next - stem, green, green);
                        for (int side = -1; side <= 1; side += 2)
                        {
                            var tip = next + (along * side - outward * .48f - Up * t) * R(.22f, .41f);
                            var joint = Vector3.Lerp(next, tip, .47f) + Up * .05f;
                            var width = (Up - outward) * R(.076f, .124f);
                            Patch(next, joint + width, tip, joint - width, green, lime, lime, green);
                        }
                        vine = next;
                    }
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
                    if (m.UV[i].x != LeafTag) m.UV[i] = new Vector2(p.x, p.z);
                }
            }

            // Broken pieces of the old causeway sit at the edge of the
            // walkable bank. A missing corner interrupts the two gold bands
            // and exposes a darker sawn face. No new wall or collision.
            void Relic(Vector3 o,Vector3 d,int seed)
            {
                var side=Side(d);
                var slate=Wash(C(0x31464b),.63f);
                var exposed=Wash(C(0x859382),.67f);
                var bevel=Wash(C(0xbab997),.72f);
                var stalk=Wash(C(0x7d9457),.68f);
                var gilt=Wash(C(0xe4b172),.72f);
                var top=o+Up*(.158f+.022f*seed)+d*.018f;
                Vector3 Lip(int k)
                {
                    float a=Turn*(k%6)/6;
                    float h=k==2?.086f:k==3?-.073f:0;
                    return top+d*(.22f*Mathf.Cos(a))+side*(.176f*Mathf.Sin(a))+Up*h;
                }
                for(int i=0;i<6;i++)
                {
                    var p=Lip(i);
                    var q=Lip((i+1)%6);
                    var a=o+(p-top)*1.17f;
                    var b=o+(q-top)*1.17f;
                    a.y=b.y=o.y-.034f;
                    var x=Vector3.Lerp(p,top,.18f)+Up*.038f;
                    var y=Vector3.Lerp(q,top,.18f)+Up*.038f;
                    var face=i%3==0?slate:exposed;
                    var cap=i==4||i==0?stalk:exposed;
                    Patch(b,a,p,q,slate,slate,face,face);
                    Patch(q,p,x,y,face,face,bevel,cap);
                    m.Triangle(y,x,top+Up*.04f,cap,bevel,cap);
                    if(i==2 || i==3)continue;
                    var u=Vector3.Lerp(a,p,.77f)+(p-top)*.021f;
                    var v=Vector3.Lerp(b,q,.77f)+(q-top)*.021f;
                    Patch(v,u,Vector3.Lerp(u,p,.57f),Vector3.Lerp(v,q,.57f),slate,gilt,gilt,bevel);
                }
            }

            // Raised central rib, wandering lateral roots and small fans
            // of bracken. The tips sink below terrain, with no floating ends.
            void RootFan(Vector3 o,Vector3 d,int seed)
            {
                var side=Side(d);
                var bark=C(0x583f36);
                var light=C(0xa27b54);
                var dark=C(0x203535);
                var moss=sector==Sector.Basalt?C(0x558d78):C(0x819642);
                var green=C(0x456637);
                float turn=(seed%2==0?1:-1)*.08f;
                var crown=o-d*.25f;
                for(int k=-1;k<=1;k++)
                {
                    var edge=crown+side*(k*.048f);
                    var last=edge-side*.05f;
                    var rib=edge+Up*.108f;
                    var next=edge+side*.05f;
                    for(int i=1;i<=4;i++)
                    {
                        float t=i*.25f;
                        float curl=Mathf.Sin(t*5.7f+k)*turn;
                        var p=crown+d*(.66f*t)+side*(curl+k*t*.235f);
                        var width=side*(.068f*(1.12f-t));
                        var high=p+Up*(.11f*(1-t*t)-.022f*t);
                        var tint=i==2?moss:light;
                        Patch(last,p-width,high,rib,dark,dark,tint,bark);
                        Patch(rib,high,p+width,next,tint,bark,dark,dark);
                        last=p-width;rib=high;next=p+width;
                    }
                }
                for(int i=0;i<4;i++)
                {
                    var fan=D(i*2.39f+.66f*seed);
                    var basePoint=o+side*(.16f*fan.z)-d*.056f;
                    var end=basePoint+fan*.32f+Up*(.15f+.059f*i);
                    var joint=Vector3.Lerp(basePoint,end,.54f)+Up*.042f;
                    var v=Side(fan)*.086f;
                    FoldedLeaf(basePoint,joint+v,end,joint-v,dark,green,moss,green,.031f);
                }
            }

            // Small clumps of overlapping bracket fungi. Use local colours
            // rather than the saturated red and cyan reserved for combat.
            void Brackets(Vector3 o,Vector3 d)
            {
                var baseDye=C(0x513b33);
                var flesh=sector==Sector.Basalt ? C(0x6786a9) : C(0xb36a43);
                var rim=Color.Lerp(flesh,C(0xffedb5),.69f);
                for(int i=0;i<3;i++)
                {
                    var p=o+Side(d)*((i-1)*.113f)+d*(i==1?.047f:0);
                    var head=p+Up*(.232f-.067f*i);
                    var support=Side(d)*.026f;
                    Patch(p-support,p+support,head+support,head-support,baseDye,baseDye,rim,rim);
                    Vector3 Slice(int k)
                    {
                        float a=(k%6)*Turn/6f;
                        return head+(d*Mathf.Cos(a)+Side(d)*Mathf.Sin(a))*(.113f-i*.013f)-Up*.046f;
                    }
                    for(int j=0;j<6;j++)
                    {
                        var a=Slice(j);var b=Slice(j+1);
                        m.Triangle(b,a,head,rim,flesh,flesh);
                        m.Triangle(a,b,head-Up*.094f,rim,rim,baseDye);
                    }
                }
            }

            // A low broken seam between the cliff foot and the ground.
            // Neither side of a hiding place gets extra cover from flowers.
            public void Fringe(SkirmishView.Map map,Vector3 center,float radius)
            {
                float phase=R(0,Turn);
                // Old leaves take on the local pigment. Near the basalt
                // the cold grey litter picks up the colour of the firs.
                var dry = sector == Sector.Amber ? C(0xe98946) : sector == Sector.Lotus ? C(0x80b989)
                    : sector == Sector.Basalt ? C(0x82aaae) : C(0xcab95e);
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
                    // Use the existing orientation as the seed, leaving the
                    // distribution of all subsequent plants unchanged.
                    int pattern=(i+Mathf.FloorToInt(phase*3.86f))%7;
                    var foot=origin+Side(d)*.134f;
                    if(pattern==0 || pattern==3)RootFan(origin,d,i);
                    else if(pattern==2)Relic(foot,d,i);
                    else if(pattern==4)Brackets(foot,d);
                    Rosette(origin,R(.19f,.38f),6,i==0);
                    var tangent=Side(d);
                    for(int j=0;j<4;j++)
                    {
                        var pivot = origin + d * R(.10f, .33f) + tangent * R(-.26f, .26f) + Up * R(.027f, .041f);
                        var axis = D(R(0, Turn));
                        var edge = Side(axis) * R(.036f, .071f);
                        var length = R(.11f, .22f);
                        var tip = pivot + axis * (.54f * length) + Up * .015f;
                        var heel = pivot - axis * (.46f * length);
                        var light = Color.Lerp(dry, C(0xf8c27d), i == 0 ? .63f : .08f);
                        var face = Color.Lerp(C(0x386047), dry, .37f + .15f * j);
                        // Give alternate leaves a raised crease and a
                        // dark underside close to the ground.
                        var rib = pivot + Up * .024f;
                        var left = pivot + edge;
                        var right = pivot - edge + Up * .011f;
                        var dark = C(0x264439);
                        if ((j & 1) == 0)
                        {
                            m.Triangle(heel, left, rib, dark, face, light);
                            m.Triangle(rib, left, tip, light, face, dry);
                            m.Triangle(heel, rib, right, dark, face, dark);
                            m.Triangle(rib, tip, right, face, dry, dark);
                        }
                        else Patch(heel, left, tip, right, dark, face, dry, dark);
                    }
                }
            }

            // All brush geometry is authored in a unit disk, then projected
            // into the simulation ellipse. Vertex alpha sets a safe wind
            // amplitude per vertex, including the very tips at the boundary.
            public void Reeds(Vector2 center, Vector2 radii)
            {
                bool orchard = District(Mathf.Abs(center.x + center.y), center.x - center.y) != Grove.None;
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
                    at.z -= .13f * (1f - ring*ring) / radii.y;
                    // Grade the light across the entire patch. Keep
                    // the light on neighbouring leaves close, with cool,
                    // shaded roots and a faint wash of mint along the tips.
                    float exposure = Mathf.Clamp01(.54f - .22f * at.x - .27f * at.z + R(-.23f, .23f));
                    // Clumps share one sweep and one tip value, leaving
                    // breaks between groups even at the 540-pixel tier.
                    float plume=.5f+.5f*Mathf.Cos(at.x*6.2f+at.z*3.1f+center.x*.47f);
                    var shade = C(0x0a2931);
                    var face = Color.Lerp(C(0x0c4343), C(0x248073), exposure);
                    var rim = Color.Lerp(C(0x267d75), C(0xa3d46f), exposure*(.46f+.54f*plume));
                    if (orchard)
                    {
                        float band = .5f + .5f * Mathf.Cos(7 * at.x - 3 * at.z);
                        face = Color.Lerp(face, C(0x236e56), band * .48f);
                        rim = Color.Lerp(rim, C(0x72a36f), exposure * .48f);
                    }
                    // The taller blades follow the sweep of the whole clump.
                    // Arch the wide blades lower to open a scalloped edge.
                    float phase = a + R(-.34f, .34f);
                    var sweep = Scale(D(center.x + 2.3f * at.z - .6f * at.x)) * .34f;
                    float crown = 1.78f - .67f * ring * ring - .23f * (1f - plume);
                    for (int j = 0; j < 7; j++)
                    {
                        var axis = D(phase + Turn * j / 7 + R(-.17f, .17f));
                        var dir = Scale(axis);
                        float rise = j == 0 ? 1f : R(.53f, .98f);
                        var foot = at + dir * R(.03f, .17f);
                        var lean = (dir + sweep) * (1.32f - .92f * rise + R(-.09f, .19f));
                        var cross = Scale(Side(axis)) * R(.087f, .148f);
                        var lift = Up * (crown * rise);
                        var waist = foot + lift * .46f + lean * .18f;
                        var shoulder = foot + lift * .84f + lean * .55f + cross * .35f;
                        var point = foot + lift + lean + cross * R(-.7f, .5f);
                        // Broad pennants frame two slimmer vertical reeds.
                        // Preserve the same bases, reach clamp and wind mask.
                        bool tall = j == 0 || j == 3;
                        var bend = cross * (tall ? .45f : .71f) + dir * .015f;
                        if (tall)
                        {
                            waist += sweep * .24f;
                            shoulder += sweep * (.45f + .22f * plume);
                            point += sweep * (.57f + .51f * plume);
                        }
                        else
                        {
                            shoulder += sweep * (.31f * plume);
                            point += sweep * (.57f * plume) - Up * (.17f * rise);
                        }
                        var vein = Tint(face, R(.96f, 1.16f));
                        var light = Tint(rim, R(.85f, 1.04f) - .07f * axis.x - .05f * axis.z);
                        if (tall) light = Color.Lerp(light, C(0xb5de85), .21f + .17f * plume);
                        var edge = Color.Lerp(vein, light, .74f);
                        if (tall)
                        {
                            // Pinch the blade along a raised, continuous
                            // midrib. Shared positions also share wind weight.
                            var rib = Vector3.Lerp(waist, shoulder, .37f) - dir * .083f;
                            var flash = Color.Lerp(edge, C(0xcfe87c), .12f + plume * .19f);
                            var dark = Color.Lerp(face, shade, .30f);
                            m.Triangle(foot, waist + cross, rib, shade, face, flash);
                            m.Triangle(waist + cross, shoulder + bend, rib, face, edge, flash);
                            m.Triangle(rib, shoulder + bend, point, flash, edge, light);
                            m.Triangle(foot, rib, waist - cross, shade, vein, dark);
                            m.Triangle(rib, shoulder - bend, waist - cross, vein, edge, dark);
                            m.Triangle(rib, point, shoulder - bend, vein, light, edge);
                        }
                        else
                        {
                            m.Triangle(foot, waist + cross, waist - cross, shade, vein, face);
                            Patch(waist + cross, shoulder + bend, shoulder - bend, waist - cross,
                                vein, edge, vein, face);
                            m.Triangle(shoulder + bend, point, shoulder - bend, edge, light, vein);
                        }
                    }
                    var runner = D(phase + 2.4f);
                    var end = at + Scale(runner) * .79f + Up * R(.22f, .58f);
                    var span = Scale(Side(runner)) * .16f;
                    var joint = Vector3.Lerp(at, end, .59f) + Up * .15f;
                    Patch(at, joint + span, end, joint - span, shade, face, rim, face);
                }
                // Vary the skirt height in short runs so the edge reads as
                // groups of younger leaves instead of a continuous trim.
                const int skirts = 61;
                for (int k = 0; k < skirts; k++)
                {
                    float angle = (k + R(-.35f, .35f)) * Turn / skirts;
                    var dir = D(angle);
                    float band = Mathf.Sin(8 * angle + center.x);
                    var root = dir * R(.69f, .87f) - Up * .09f;
                    var tip = dir * R(1.09f, 1.4f) + Scale(Side(dir)) * R(-.50f, .37f)
                        + Up * (R(.37f, .77f) + .13f * band);
                    Blade(root, tip, Scale(Side(dir)) * R(.096f, .15f), .09f,
                        C(0x0b3438), C(0x14514e), Color.Lerp(C(0x1e615d), C(0x368472), R(0, 1)));
                }
                // Four fine seed heads punctuate the canopy. Use the same
                // material, wind and boundary pass as the rest of the patch.
                float start = R(0, Turn);
                for (int k = 0; k < 4; k++)
                {
                    var dir = D(start + k * 2.4f);
                    var root = dir * R(.29f, .63f) - Up * .075f;
                    var axis = Scale(dir) * R(.12f, .31f) + Up * R(1.22f, 1.51f);
                    var width = Scale(Vector3.right) * .019f;
                    var stem = root + axis;
                    m.Quad(root - width, root + width, stem + width, stem - width, C(0x163f43), C(0x598880));
                    var husk = C(0x9a9d55);
                    var bud = C(0xf2da93);
                    for (int j = 0; j < 4; j++)
                    {
                        var basePoint = stem - axis * (.034f * j);
                        var reach = width * ((j % 2 == 0 ? 1f : -1f) * (3f + j));
                        var point = basePoint + reach + axis * (.092f - j * .009f);
                        var hull = Vector3.Lerp(basePoint, point, .42f);
                        Patch(basePoint, hull - width, point, hull + width, husk, C(0xd4b86a), bud, husk);
                    }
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
                    // Validate the final mesh, including its allowance for
                    // maximum gusts. A pressed blade only gets shorter, so
                    // checking both projection endpoints covers all bends.
                    float x = (p.x - center.x) / radii.x;
                    float z = (p.z - center.y) / radii.y;
                    float h = Mathf.Max(0, p.y - 1f);
                    float far = z + .86f * h / radii.y;
                    if (Mathf.Sqrt(x*x + z*z) > safeRadius + .0001f ||
                        Mathf.Sqrt(x*x + far*far) + .25f * h / shortAxis > safeRadius + .0001f)
                        throw new BuildFailedException("Reed exceeds cover or camera envelope at " + center);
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
                var sector = JadeWild.Region(crown.pos[0], crown.pos[1]);
                var grove = JadeWild.District(across, along);
                int seed = Mathf.RoundToInt(Mathf.Abs(at.x + at.z) * 173 + (at.x - at.z) * 83);
                var dir = new Vector3(Mathf.Cos(seed), 0, Mathf.Sin(seed));
                float best = 2.72f;
                int links = 0;
                int first = mesh.Points.Count;
                var wild = new JadeWild(mesh, seed + 4851, sector);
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
                    wild.Join(at, r, offset, other.radius, grove == JadeWild.Grove.Shrine);
                    links++;
                }
                wild.Wall(at, dir, r, group[i] == i, links, grove);
                for (int j = first; j < mesh.Points.Count; j++)
                {
                    var d = mesh.Points[j] - at;
                    if (d.x*d.x + d.z*d.z > r*r + .0001f)
                        throw new BuildFailedException("Jade rock exceeds collision envelope.");
                    // Check the finished mesh too, including the rock foot
                    // and joins built outside Fit. See ViewCeiling above.
                    float h = Mathf.Max(0, mesh.Points[j].y - 1f);
                    float far = d.z + .86f * h;
                    if (Mathf.Sqrt(d.x*d.x + far*far) + .25f*h > r + .3001f)
                        throw new BuildFailedException("Jade canopy exceeds camera envelope at rock " + i);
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
                var bank = JadeWild.Region(o.pos[0], o.pos[1]);
                new JadeWild(patch, 1277 + i * 41, bank).Fringe(map, new Vector3(o.pos[0], -.050f, o.pos[1]), o.radius);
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
