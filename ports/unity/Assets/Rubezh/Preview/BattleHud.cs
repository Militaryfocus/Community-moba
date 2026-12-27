using UnityEngine;

namespace Rubezh.Preview
{
    // Geometry is in GUI space; the same rectangles drive painting and touch input.
    internal static partial class BattleHud
    {
        private static readonly Color Ink = new Color(.035f, .09f, .13f, .86f);
        internal static readonly Color Cyan = new Color(.28f, .77f, .92f);
        internal static readonly Color Amber = new Color(.96f, .72f, .36f);
        private static Texture2D disc;
        private static GUIStyle label;

        internal static Rect SafeArea
        {
            get
            {
                var safe = Screen.safeArea;
                return new Rect(safe.xMin, Screen.height - safe.yMax, safe.width, safe.height);
            }
        }

        internal static float Scale => SafeArea.height / 720f;
        internal static Rect Centered(Vector2 center, float diameter) =>
            new Rect(center.x - diameter * .5f, center.y - diameter * .5f, diameter, diameter);
        internal static bool Hits(Rect bounds, Vector2 point) =>
            (point - bounds.center).sqrMagnitude <= bounds.width * bounds.width * .25f;

        internal static Rect Action(float fromRight, float fromBottom, float diameter)
        {
            var safe = SafeArea;
            var s = Scale;
            return Centered(new Vector2(safe.xMax - fromRight * s, safe.yMax - fromBottom * s), diameter * s);
        }

        internal static Vector2 StickCenter()
        {
            var safe = SafeArea;
            return new Vector2(safe.xMin + Mathf.Min(safe.width * .20f, 320 * Scale), safe.yMax - 147 * Scale);
        }

        private static Texture2D Disc
        {
            get
            {
                if (disc != null) return disc;
                const int size = 128;
                disc = new Texture2D(size, size, TextureFormat.RGBA32, false);
                disc.name = "Battle HUD circle mask";
                disc.hideFlags = HideFlags.HideAndDontSave;
                disc.wrapMode = TextureWrapMode.Clamp;
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float distance = new Vector2(x + .5f - size * .5f, y + .5f - size * .5f).magnitude;
                        pixels[y * size + x] = new Color32(255, 255, 255,
                            (byte)Mathf.RoundToInt(Mathf.Clamp01((size * .5f - distance) * .75f) * 255f));
                    }
                disc.SetPixels32(pixels);
                disc.Apply(false, true);
                return disc;
            }
        }

        internal static void Fill(Rect bounds, Color tint, bool round = false)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(bounds, round ? Disc : Texture2D.whiteTexture);
            GUI.color = old;
        }

        internal static void Text(Rect bounds, string value, int size, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;
            label ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip,
                padding = new RectOffset(0, 0, 0, 0)
            };
            label.fontSize = size;
            label.normal.textColor = new Color(.015f, .03f, .045f,tint.a);
            GUI.Label(new Rect(bounds.x + 1, bounds.y + 2, bounds.width, bounds.height), value, label);
            label.normal.textColor = tint;
            GUI.Label(bounds, value, label);
        }

        private static Rect Inset(Rect bounds, float px) =>
            new Rect(bounds.x + px, bounds.y + px, bounds.width - 2 * px, bounds.height - 2 * px);

        internal static void Dial(Rect bounds, string glyph, Color tint, bool active = false, bool dim = false)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (dim) tint = Color.Lerp(tint, new Color(.48f, .56f, .61f), .75f);
            Fill(bounds, new Color(.025f, .055f, .075f, .93f), true);
            Fill(Inset(bounds,bounds.width*.066f), Color.Lerp(Ink,tint,active?.55f:.18f), true);
            Bezel(bounds,tint,active,dim);
            if (glyph.Length != 0)
                Text(bounds, glyph, Mathf.RoundToInt(bounds.width * (glyph.Length > 2 ? .27f : .37f)),
                    dim ? new Color(.85f, .89f, .93f) : Color.white);
        }

        internal static void Symbol(Rect bounds, string kind, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;
            var size = bounds.width * .27f;
            var center = bounds.center;
            void Stroke(float ax, float ay, float bx, float by)
            {
                var start = center + new Vector2(ax, ay) * size;
                var end = center + new Vector2(bx, by) * size;
                var delta = end - start;
                var matrix = GUI.matrix;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, start);
                Fill(new Rect(start.x, start.y - size * .08f, delta.magnitude, size * .16f), tint);
                GUI.matrix = matrix;
            }
            switch (kind)
            {
                case "attack":
                    Stroke(-.65f, .69f, .65f, -.64f);
                    Stroke(-.62f, .05f, -.04f, .63f);
                    Stroke(.30f, -.64f, .65f, -.64f);
                    Stroke(.65f, -.64f, .65f, -.29f);
                    break;
                case "dash":
                case "haste":
                    Stroke(-.72f, -.58f, -.12f, 0); Stroke(-.12f, 0, -.72f, .58f);
                    goto case "projectile";
                case "projectile":
                    Stroke(-.54f, 0, .73f, 0);
                    Stroke(.17f, -.52f, .73f, 0); Stroke(.73f, 0, .17f, .52f);
                    break;
                case "shield":
                    Stroke(-.62f, -.58f, .62f, -.58f);
                    Stroke(-.62f, -.58f, -.48f, .27f); Stroke(.62f, -.58f, .48f, .27f);
                    Stroke(-.48f, .27f, 0, .70f); Stroke(.48f, .27f, 0, .70f);
                    break;
                case "exposed":
                case "concealed":
                    Stroke(-.85f, 0, -.38f, -.40f);
                    Stroke(-.38f, -.40f, .38f, -.40f);
                    Stroke(.38f, -.40f, .85f, 0);
                    Stroke(.85f, 0, .38f, .40f);
                    Stroke(.38f, .40f, -.38f, .40f);
                    Stroke(-.38f, .40f, -.85f, 0);
                    Fill(Centered(center, size * .42f), tint, true);
                    if(kind=="concealed")Stroke(-.80f, -.75f, .80f, .75f);
                    break;
                case "heal":
                    Stroke(-.65f, 0, .65f, 0); Stroke(0, -.65f, 0, .65f);
                    break;
                default: // area, target and aura
                    Stroke(0, -.72f, .72f, 0); Stroke(.72f, 0, 0, .72f);
                    Stroke(0, .72f, -.72f, 0); Stroke(-.72f, 0, 0, -.72f);
                    if (kind == "target") Fill(Centered(center, size * .32f), tint, true);
                    else { Stroke(-.31f, 0, .31f, 0); if (kind == "warcry") Stroke(0, -.31f, 0, .31f); }
                    break;
            }
        }

        internal static Vector2 StickInput(Vector2 delta)
        {
            var input=ArenaPresentation.StickInput(new System.Numerics.Vector2(delta.x,delta.y),Scale);
            return new Vector2(input.X,input.Y);
        }

        internal static void Stick(Vector2 center, Vector2 direction, bool active)
        {
            var s = Scale;
            if(Event.current.type!=EventType.Repaint)return;
            var travel=active ? new Vector2(direction.x,-direction.y)*(ArenaPresentation.StickRadius*s) : Vector2.zero;
            var thumb=center+travel;
            if(Enamel==null)
            {
                Fill(Centered(center,156*s),new Color(.08f,.28f,.42f,.5f),true);
                Fill(Centered(thumb,65*s),Cyan,true);
                return;
            }
            Plate(Centered(center,162*s),576,0,192,192,new Color(1,1,1,active?1f:.75f));
            if(active && direction.sqrMagnitude>.000001f)
            {
                // One atlas sample for wake, bright arc and outward pointer.
                float force=Mathf.Clamp01(direction.magnitude);
                var matrix=GUI.matrix;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(travel.y,travel.x)*Mathf.Rad2Deg,center);
                Plate(new Rect(center.x,center.y-28*s,110*s,56*s),
                    768,256,128,64,new Color(1,1,1,.28f+.72f*force));
                GUI.matrix=matrix;
            }
            Plate(Centered(thumb,67*s),768,0,192,192,new Color(1,1,1,active?1f:.83f));
        }
    }
}
