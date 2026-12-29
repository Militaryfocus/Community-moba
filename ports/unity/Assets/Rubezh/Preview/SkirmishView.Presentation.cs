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
                FinishHeroPose(i);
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

        public Texture2D sigilSheetC, sigilSheetD, sigilSheetE;

        private Texture2D IconPage(int icon)
        {
            if (icon < 0 || icon >= ArenaPresentation.IconCount) return null;
            return (icon / 16) switch
            {
                0 => sigilSheetA, 1 => sigilSheetB, 2 => sigilSheetC, 3 => sigilSheetD, _ => sigilSheetE
            };
        }

        internal static void DrawIconTile(Rect bounds,Texture2D page,int icon)
        {
            if (Event.current.type != EventType.Repaint || page == null || icon < 0) return;
            GUI.DrawTextureWithTexCoords(bounds,page,new Rect((icon%4)*.25f,
                ArenaPresentation.TextureRow(icon)*.25f,.25f,.25f));
        }

        // Bridge for the Editor assembly. Addresses are derived from the same
        // live hero, slot and clip table used when drawing the battle HUD.
        public static int SkillPigment(int icon,out int slot,out int cut,out int edge)
        {
            foreach(var pair in HeroSkillClips)
            {
                int first=ArenaPresentation.SkillIcon(pair.Key,1);
                int local=icon-first;
                if(first<0 || local<0 || local>=pair.Value.Length)continue;
                var art=ArenaSkillLight.For(pair.Value[local]);
                if(!art.Valid)break;
                slot=local+1;cut=(int)art.Main;edge=(int)art.Edge;
                return art.Dye;
            }
            slot=cut=edge=0;
            return 0;
        }

        private void SkillJewels(Rect bounds,int slot,bool ready,bool pressed,Color border)
        {
            float d=bounds.width;
            float dot=Mathf.Max(2f,d*.067f);
            var active=pressed?Color.white:Color.Lerp(border,Color.white,.49f);
            if(slot==3)
            {
                // Three capstones sit inside the circular hit area. Keep
                // the dark silhouette on cooldown to identify the ultimate.
                for(int i=-1;i<=1;i++)
                {
                    float x=bounds.center.x+d*i*.118f;
                    float y=bounds.y+d*(i==0?.047f:.067f);
                    float radius=dot*(i==0?1.43f:.82f);
                    BattleHud.Fill(BattleHud.Centered(new Vector2(x,y),radius),
                        ready?active:new Color(.37f,.29f,.19f),true);
                }
            }
            if(!ready || sim.Upgrades==null)return;
            var branch=sim.Upgrades.Chosen(playerIndex,slot-1);
            if(branch==SkillUpgradeState.Choice.None)return;
            // A tall amber gem for a committed potency upgrade. Two cool
            // points for tempo. Pending choices never light either symbol.
            bool power=branch==SkillUpgradeState.Choice.Potency;
            var tint=power?new Color(1,.74f,.24f):new Color(.47f,1,.93f);
            for(int i=0;i<(power?1:2);i++)
            {
                // Offset the socket to the rim at four o'clock. The
                // baked slot diamonds remain visible at six o'clock.
                var socket=new Vector2(bounds.center.x+.377f*d+(power?0f:(.5f-i)*dot*.79f),
                    bounds.center.y+.234f*d+(power?0f:(i-.5f)*dot*1.18f));
                BattleHud.Fill(BattleHud.Centered(socket,dot*1.65f),new Color(.04f,.09f,.14f),true);
                BattleHud.Fill(BattleHud.Centered(socket,dot*(power?1.27f:.86f)),tint,true);
            }
        }

        private void DrawSigil(Rect bounds, int icon, Color border, bool pressed=false,
            float remaining=0f, float cycle=0f, string fallback="attack",int slot=0)
        {
            if (Event.current.type != EventType.Repaint) return;
            bool combat=slot>=1 && slot<=3 && sim!=null;
            bool unlocked=!combat || sim.SkillUnlocked(playerIndex,slot);
            bool supplied=!combat || (unlocked && sim.CanFundSkill(playerIndex,slot));
            bool ready=combat && remaining<=0 && supplied;
            Texture2D page = IconPage(icon);
            if (page == null)
            {
                BattleHud.Dial(bounds,"",border,pressed);
                BattleHud.Symbol(bounds,fallback,Color.white);
                return;
            }
            var center=bounds.center;
            float d=bounds.width;
            if(ready && !pressed)
            {
                float wave=ArtMotion?.5f+.5f*Mathf.Sin(Time.unscaledTime*3.1f+slot):.45f;
                Color rim=border;rim.a=slot==3?.29f+.19f*wave:.18f+.13f*wave;
                BattleHud.Fill(BattleHud.Centered(center,d*(1.042f+.021f*wave)),rim,true);
            }
            if (pressed) BattleHud.Fill(BattleHud.Centered(center,d*1.12f),new Color(.56f,.91f,1f,.4f),true);
            BattleHud.Fill(bounds,new Color(.012f,.033f,.069f,.98f),true);
            Rect art=BattleHud.Centered(center,d*(pressed ? .856f : .89f));
            var old=GUI.color;
            GUI.color=!unlocked?new Color(.36f,.42f,.52f,1f):remaining>0?new Color(.62f,.67f,.76f,1f):
                !supplied?new Color(.47f,.54f,.73f,1f):pressed?new Color(.85f,.95f,1f):Color.white;
            var paint=GUI.color;paint.a*=old.a;GUI.color=paint;
            DrawIconTile(art,page,icon);
            GUI.color=new Color(1f,1f,1f,old.a);
            if (remaining>0f)
            {
                int slice=ArenaPresentation.RemainingSlice(remaining,cycle);
                if(cooldownMask!=null)
                    GUI.DrawTextureWithTexCoords(art,cooldownMask,new Rect((slice%8)*.125f,(slice/8)*.125f,.125f,.125f));
                BattleHud.Recharge(bounds,slice);
                BattleHud.Text(bounds,Mathf.CeilToInt(remaining).ToString(),Mathf.RoundToInt(d*.37f),Color.white);
            }
            GUI.color=old;
            BattleHud.Bezel(bounds,border,pressed,remaining>0 || !supplied);
            if(combat)SkillJewels(bounds,slot,ready,pressed,border);
        }
    }
}
