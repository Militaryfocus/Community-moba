using Rubezh.Simulation;
using UnityEngine;
using Cut=Rubezh.Preview.ArenaSkillLight.Cut;
using FlashKind=Rubezh.Simulation.OfflineSkirmish.SkillVisualKind;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private int motifCount;
        private SkillFlash[] launchFlashes;

        // Keep only this frame's strongest visible impulse. The forest uses
        // the continuous envelope. Camera recoil is a one-shot, rate limited
        // across simultaneous casts, subframes and slow spectator playback.
        private float impactKick,shockForce;
        private Vector3 impactOrigin,shockWorld;
        private uint lastKick;
        private bool hasKicked;
        private bool VisibleShock(out Vector3 world,out float force)
        {
            world=shockWorld;
            force=shockForce;
            return force>0;
        }
        private void Impulse(Vector3 point,float scale,float t)
        {
            if(t<0 || t>=1 || scale<=0 || matchPaused || playbackPaused || !ArtMotion)return;
            float weight=scale*(1f-t)*(1f-t);
            if(weight<=shockForce)return;
            var v=battleCamera.WorldToViewportPoint(point);
            if(v.z<=0 || v.x<0 || v.x>1 || v.y<0 || v.y>1)return;
            shockWorld=point;
            shockForce=weight;
        }
        private void ResolveImpulse(uint tick)
        {
            if(tick<lastKick)hasKicked=false;
            if(shockForce<.43f || (hasKicked && tick-lastKick<6))return;
            hasKicked=true;
            lastKick=tick;
            impactOrigin=shockWorld;
            impactKick=shockForce;
        }

        // Silhouettes and secondary sparks share the original one-mesh
        // budget. Reserve space for confirmed contacts and telegraphs.
        private bool MotifRoom=>motifCount<(RichLight?50*ArtParticles:5) &&
            rayVertices.Count<(quadLimit-28)*4;
        private void Motif(Vector3 p,Cut brush,Color tint,float span,float angle,bool ground=false)
        {
            if(!MotifRoom || tint.a<.025f || span<.02f || brush==Cut.None)return;
            motifCount++;
            float c=Mathf.Cos(angle)*span,s=Mathf.Sin(angle)*span;
            var right=ground?Vector3.right:rayRight;
            var up=ground?Vector3.forward:rayUp;
            var x=right*c+up*s;
            var y=up*c-right*s;
            LightQuad(p-x-y,p-x+y,p+x+y,p+x-y,tint,tint,(int)brush);
        }

        private static Color Inlay(ArenaSkillLight recipe,Color tint,float amount)
        {
            int dye=recipe.Dye;
            var color=new Color((dye>>16)/255f,((dye>>8)&255)/255f,(dye&255)/255f,tint.a);
            return Color.Lerp(tint,color,amount);
        }

        // A separate, fixed-size ledger keeps cast ornaments out of the
        // combat text and damage-area queues. Drop on the first hidden tick.
        private void RefreshLaunches(uint tick)
        {
            if(launchFlashes==null)return;
            for(int j=0;j<launchFlashes.Length;j++)
            {
                ref var f=ref launchFlashes[j];
                if(!f.Cue.HasOrigin)continue;
                if(tick-f.Tick>=15 || !TeamView.Refresh(sim,sim.LocalTeam,ref f.Cue) ||
                    !f.Cue.HasOrigin || !sim.CanSeePoint(sim.LocalTeam,f.Cue.Origin))f=default;
            }
        }
        private void RememberLaunch(OfflineSkirmish.SkillVisualCue cue,uint tick)
        {
            if(launchFlashes==null || !cue.HasOrigin || cue.Owner<0 || cue.Owner>=launchFlashes.Length/3 ||
                cue.Slot<1 || cue.Slot>3 || !sim.CanSeePoint(sim.LocalTeam,cue.Origin))return;
            launchFlashes[cue.Owner*3+cue.Slot-1]=new SkillFlash{Cue=cue,Tick=tick};
        }
        private void CastLights(uint tick,float extra)
        {
            if(launchFlashes==null)return;
            for(int j=0;j<launchFlashes.Length && MotifRoom;j++)
            {
                var f=launchFlashes[j];
                var cue=f.Cue;
                if(!cue.HasOrigin || cue.Owner<0 || !sim.CanSeeHero(sim.LocalTeam,cue.Owner) ||
                    !sim.CanSeePoint(sim.LocalTeam,cue.Origin) ||
                    (cue.Target>=0 && !sim.CanSeeHero(sim.LocalTeam,cue.Target)))continue;
                LaunchLight(Raised(cue.Origin,.88f),ArtClip(cue.Owner,cue.Slot),
                    SkillColor(cue.Owner),tick-f.Tick+extra);
            }
        }

        // The ornament gathers at the witnessed release point. No moving
        // target, lead direction, range ring or extra damage tick is implied.
        private void LaunchLight(Vector3 p,string clip,Color shade,float age)
        {
            if(!MotifRoom || !InShot(p))return;
            var art=ArenaSkillLight.For(clip);
            float strength=art.Intensity(age);
            if(strength<=0)return;
            float u=age/art.Duration;
            float gather=Mathf.Clamp01(u/.28f);
            float trail=Mathf.Clamp01((u-.28f)/.72f);
            float angle=art.Tilt+(ArtMotion?art.Spin*u:0);
            float span=art.Size*(.61f+.39f*gather+.36f*trail);
            var main=Inlay(art,shade,.64f);
            main.a=.93f*strength;
            p+=Vector3.up*(.42f*trail*trail);
            Motif(p,art.Main,main,span,angle);
            if(!RichLight || !ArtMotion)return;
            var edge=Inlay(art,shade,.24f);
            edge.a=.81f*strength;
            float spread=art.Size*(.79f-.44f*gather+.57f*trail);
            for(int side=-1;side<=1;side+=2)
            {
                var wing=p+rayRight*(side*Mathf.Cos(angle)*spread)+rayUp*(side*Mathf.Sin(angle)*spread);
                Motif(wing,art.Edge,edge,span*(.46f+.13f*trail),angle+side*1.12f);
            }
        }

        private void SkillBloom(Vector3 p,FlashKind kind,string clip,Color shade,float age)
        {
            var art=ArenaSkillLight.For(clip);
            if(!art.Valid || kind==FlashKind.Cast || !InShot(p))return;
            if(kind is FlashKind.Impact or FlashKind.Link or FlashKind.Zone)
                Impulse(p,art.Force,age/8f);
            if(!MotifRoom)return;
            float t=age/12f;
            if(t>=1)return;
            bool aura=kind is FlashKind.Heal or FlashKind.Shield or FlashKind.Control;
            var tint=Inlay(art,shade,aura?.14f:.55f);
            tint.a=(1f-t)*(aura?.64f:.86f);
            float angle=art.Tilt+(ArtMotion?art.Spin*t:0);
            float span=art.Size*(.74f+.54f*t);
            if(aura)p+=Vector3.up*(.31f+.57f*t);
            Motif(p,art.Edge,tint,span,angle);
            if(!RichLight || !ArtMotion || !MotifRoom)return;
            tint.a*=.81f;
            int bits=art.Force>.6f?4:2;
            for(int k=0;k<bits && MotifRoom;k++)
            {
                float a=angle+6.283185f*k/bits;
                var side=rayRight*Mathf.Cos(a)+rayUp*Mathf.Sin(a);
                var flake=p+side*(span*(.46f+.72f*t))+Vector3.up*(t*(aura?.52f:.37f-t*.8f));
                Motif(flake,art.Main,tint,span*(.39f-.16f*t),a+t);
            }
        }
        private void FieldPattern(string clip,Vector3 center,float radius,float phase,bool active,
            float windup,float drift,Color tint)
        {
            if(!RichLight || !ArtMotion || !MotifRoom || (clip=="volley" && active && phase>=.47f))return;
            var art=ArenaSkillLight.For(clip);
            if(!art.Valid)return;
            bool drawIn=clip is "black_hole" or "weave" or "binds";
            float reach=active?(drawIn?.74f-.54f*phase:.36f+.38f*phase):.73f-.18f*windup;
            // The six-second clock wraps at two pi. Use a whole number
            // of turns to keep the ornament continuous across that seam.
            float turns=Mathf.Abs(art.Spin)>1.5f?2f:1f;
            float angle=art.Tilt+drift*(art.Spin>0?turns:-turns);
            tint=Inlay(art,tint,.29f);
            tint.a*=active?1f-phase:.37f+.56f*windup;
            int n=ArtTier>1?5:3;
            for(int k=0;k<n && MotifRoom;k++)
            {
                float a=angle+6.283185f*k/n;
                Motif(center+Heading17(a)*(radius*reach),art.Edge,tint,
                    radius*(.1f+.045f*art.Size),a+(drawIn?1.57f:-1.57f),true);
            }
        }
    }
}
