using UnityEngine;
using Rubezh.Simulation;
using N2 = System.Numerics.Vector2;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Texture2D sigilSheetA, sigilSheetB, enamel;
        public Transform lobbyPanorama;
        public float panoramaAspect;
        private Texture2D cooldownMask;
        private ArenaPresentation.Motion[] heroMotion;
        private Wound[] wounds;
        private readonly float[] skillCycle = new float[3];

        // Brief light segment behind the health bar. Numeric damage comes
        // exclusively from the simulation's existing combat hit event stream.
        private struct Wound
        {
            public float Start, OldFraction;
        }

        private void DrawWound(int index, Rect bar, float fraction)
        {
            ref var w = ref wounds[index];
            float age = (Time.unscaledTime - w.Start) / .46f;
            if (age >= 1f || age < 0f || w.OldFraction <= fraction) return;
            float edge = Mathf.Lerp(w.OldFraction, fraction, Mathf.SmoothStep(0f,1f,age));
            BattleHud.Fill(new Rect(bar.x+bar.width*fraction,bar.y,bar.width*(edge-fraction),bar.height),
                new Color(1f,.83f,.58f,.93f));
        }

        private void PresentHeroes()
        {
            float t = playbackPaused || sim.Ended ? 1f : Mathf.Clamp01((float)(timeBank*MatchMotion.TickRate));
            for (int i=0;i<proxies.Length;i++)
            {
                if (!heroMotion[i].Valid || !proxies[i].activeSelf) continue;
                N2 p = heroMotion[i].Sample(t,out float facing);
                float height=.02f;
                if(deathUntil[i]>0f && actorSkillClips[i].Length==3 && actorSkillClips[i][0]=="ram"
                    && legacy[i]!=null && legacy[i]["death"] is AnimationState fall)
                    height+=HeroArtScale*ArenaPresentation.GranitFallLift(fall.normalizedTime);
                proxies[i].transform.SetPositionAndRotation(new Vector3(p.X,height,p.Y),
                    Quaternion.Euler(0f,90f - facing*Mathf.Rad2Deg,0f));
            }
            if(localRig!=null)
            {
                var channel=sim.RecallStatus(playerIndex);
                localRig.SetRecall(!ReadOnlyView && sim.PlayerAt(playerIndex).Alive
                    ? ArenaPresentation.RecallPhase(sim.TickIndex,channel.End,channel.Duration,playbackPaused?0f:t) : -1f);
            }
            RenderGromhardHooks();
        }

        // One small shared mask atlas, created once outside combat. Each dial
        // uses a single textured quad instead of a rotating series of GUI strips.
        private static Texture2D BuildCooldownMask()
        {
            const int cell=64, width=cell*8;
            var tex = new Texture2D(width,width,TextureFormat.RGBA32,false)
            {
                name="Skill progress", hideFlags=HideFlags.HideAndDontSave,
                wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear
            };
            var pixels = new Color32[width*width];
            for(int y=0;y<cell;y++)
            for(int x=0;x<cell;x++)
            {
                float dx=(x+.5f)/cell-.5f,dy=(y+.5f)/cell-.5f;
                float radius=Mathf.Sqrt(dx*dx+dy*dy);
                if(radius>.49f) continue;
                float angle=Mathf.Repeat(-Mathf.Atan2(dx,dy)/(2f*Mathf.PI),1f);
                int start=Mathf.Max(1,Mathf.CeilToInt(angle*63f));
                for(int n=start;n<=63;n++)
                {
                    int offset=(y+n/8*cell)*width+x+(n%8)*cell;
                    pixels[offset]=new Color32(4,11,27,196);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false,true);
            return tex;
        }

        private Texture2D sigilSheetC;
        // A single atlas for the nine new gestures. Build once, no work per cast.
        private static Texture2D BuildConstellationSheet()
        {
            const int cell=96, width=cell*4;
            var atlas=new Texture2D(width,width,TextureFormat.RGBA32,false);
            var pixels=new Color32[width*width];
            for(int icon=0;icon<9;icon++)
            {
                Color tint=icon<3?new Color(1f,.68f,.18f):icon<6?new Color(1,.24f,.28f):new Color(.55f,.49f,1f);
                for(int y=0;y<cell;y++)for(int x=0;x<cell;x++)
                {
                    float u=(x+.5f)*2f/cell-1f, w=(y+.5f)*2f/cell-1f;
                    float a=(u+w)*.7071f, b=(w-u)*.7071f, r=Mathf.Sqrt(u*u+w*w);
                    if(r>.98f)continue;
                    float theta=Mathf.Atan2(w,u);
                    bool ink=icon switch
                    {
                        0 => Mathf.Abs(b)<.056f || a>.07f && Mathf.Abs(b)<.46f-a*.61f,
                        1 => Mathf.Abs(Mathf.Abs(u+.68f*Mathf.Abs(w))-.19f)<.084f && Mathf.Abs(w)<.63f,
                        2 => Mathf.Abs(Mathf.Repeat(a+.16f,.32f)-.16f)<.047f && Mathf.Abs(b)<.6f-Mathf.Abs(a)*.3f,
                        3 => Mathf.Abs(b+.6f*a*a)<.14f*(1f-a) && a>-.64f,
                        4 => Mathf.Min(Mathf.Abs(a),Mathf.Abs(b))<.106f && r<.78f,
                        5 => Mathf.Abs(Mathf.Abs(u)+.5f*Mathf.Abs(w)-.37f)<.072f || r<.14f,
                        6 => r<.19f+.62f*Mathf.Pow(Mathf.Abs(Mathf.Cos(theta*2)),9),
                        7 => Mathf.Abs(r-.47f-.15f*Mathf.Sin(3*theta))<.068f || r<.13f,
                        _ => r>.24f && r<.79f && Mathf.Sin(theta*3f+r*16f)>.15f
                    };
                    Color c=Color.Lerp(new Color(.022f,.04f,.107f),tint,.36f*(1f-r));
                    if(r>.87f)c=tint*.76f;
                    else if(ink&&r<.79f)c=Color.Lerp(tint,Color.white,.82f-r*.56f);
                    c.a=1f;
                    pixels[(ArenaPresentation.TextureRow(icon)*cell+y)*width+(icon%4)*cell+x]=c;
                }
            }
            atlas.SetPixels32(pixels);atlas.Apply(false,true);return atlas;
        }

        private void DrawSigil(Rect bounds, int icon, Color border, bool pressed=false,
            float remaining=0f, float cycle=0f, string fallback="attack")
        {
            if (Event.current.type != EventType.Repaint) return;
            Texture2D page = icon < 16 ? sigilSheetA : icon < 32 ? sigilSheetB : sigilSheetC;
            if (page == null || icon < 0 || icon >= 41)
            {
                BattleHud.Dial(bounds,"",border,pressed);
                BattleHud.Symbol(bounds,fallback,Color.white);
                return;
            }
            var center=bounds.center;
            float d=bounds.width;
            if (pressed) BattleHud.Fill(BattleHud.Centered(center,d*1.12f),new Color(.56f,.91f,1f,.4f),true);
            BattleHud.Fill(bounds,new Color(.012f,.033f,.069f,.98f),true);
            Rect art=BattleHud.Centered(center,d*(pressed ? .856f : .89f));
            var old=GUI.color;
            GUI.color=remaining>0 ? new Color(.62f,.67f,.76f,1f) : Color.white;
            GUI.DrawTextureWithTexCoords(art,page,new Rect((icon%4)*.25f,ArenaPresentation.TextureRow(icon)*.25f,.25f,.25f));
            GUI.color=Color.white;
            if (remaining>0f)
            {
                int slice=ArenaPresentation.RemainingSlice(remaining,cycle);
                if(cooldownMask!=null)
                    GUI.DrawTextureWithTexCoords(art,cooldownMask,new Rect((slice%8)*.125f,(slice/8)*.125f,.125f,.125f));
                BattleHud.Recharge(bounds,slice);
                BattleHud.Text(bounds,Mathf.CeilToInt(remaining).ToString(),Mathf.RoundToInt(d*.37f),Color.white);
            }
            GUI.color=old;
            BattleHud.Bezel(bounds,border,pressed,remaining>0);
        }
    }
}
