using Rubezh.Simulation;
using UnityEngine;
using Cut=Rubezh.Preview.ArenaSkillLight.Cut;
using FlashKind=Rubezh.Simulation.OfflineSkirmish.SkillVisualKind;
using Cue=Rubezh.Simulation.OfflineSkirmish.SkillVisualCue;
using Status=Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;
using N2=System.Numerics.Vector2;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private static Color MasterworkTint(string hero)=>hero switch
        {
            "granit"=>new Color(.19f,1f,.79f), "asteria"=>new Color(1f,.57f,.89f),
            "mgla"=>new Color(1f,.36f,.15f), "iskra"=>new Color(.81f,.42f,1f),
            "ratibor"=>new Color(1f,.54f,.22f), "strizh"=>new Color(.24f,1f,.57f),
            "omela"=>new Color(1f,.46f,.64f), "gorn"=>new Color(1f,.29f,.08f),
            "lada"=>new Color(.63f,1f,.97f), "tikhon"=>new Color(1f,.91f,.52f),
            "veya"=>new Color(.42f,.84f,1f), "klin"=>new Color(1f,.13f,.31f),
            _=>Sunlight
        };

        private static Cut MasterworkCut(string hero,int slot)
        {
            (Cut a,Cut b,Cut c)=hero switch
            {
                "granit"=>(Cut.Obelisk,Cut.Seal,Cut.Flint),
                "asteria"=>(Cut.Nova,Cut.Mirror,Cut.Eclipse),
                "mgla"=>(Cut.Sabre,Cut.Claw,Cut.Flame),
                "iskra"=>(Cut.Ray,Cut.Bolt,Cut.Corona),
                "ratibor"=>(Cut.Flame,Cut.Seal,Cut.Plume),
                "strizh"=>(Cut.Ray,Cut.Vine,Cut.Fan),
                "omela"=>(Cut.Petal,Cut.Vine,Cut.Claw),
                "gorn"=>(Cut.Obelisk,Cut.Flame,Cut.Flint),
                "lada"=>(Cut.Claw,Cut.Mirror,Cut.Wolf),
                "tikhon"=>(Cut.Ray,Cut.Seal,Cut.Corona),
                "veya"=>(Cut.Plume,Cut.Wisp,Cut.Ray),
                "klin"=>(Cut.Sabre,Cut.Claw,Cut.Wisp),
                _=>(Cut.Seal,Cut.Corona,Cut.Nova)
            };
            return slot==1?a:slot==2?b:c;
        }

        // All evidence comes from the current team's filtered view. A single
        // unseen tick invalidates the association, including between frames.
        private enum Duet { None, Capture, Roots, Standard, Pursuit }
        private struct PairLight
        {
            public Duet Effect;
            public int First,Second,Subject;
            public uint Tick;
            public N2 Point;
        }
        private readonly PairLight[] pairLights=new PairLight[4];
        private readonly SkillFlash[] witnessedActions=new SkillFlash[12];
        private int actionCursor;
        private uint entranceTick;
        private bool arrived;
        private bool SeenActor(int seat)=>seat>=0 && seat<sim.PlayerCount &&
            sim.CanSeeHero(sim.LocalTeam,seat) && sim.PlayerAt(seat).Alive;
        private bool SameSide(int a,int b)=>sim.PlayerAt(a).Hero.Spec.Team==sim.PlayerAt(b).Hero.Spec.Team;
        private void ForgetPairs()
        {
            System.Array.Clear(pairLights,0,pairLights.Length);
            System.Array.Clear(witnessedActions,0,witnessedActions.Length);
            arrived=false;
            entranceTick=0;
        }

        private void RememberAction(Cue c,uint tick)
        {
            if(!c.HasOrigin || !SeenActor(c.Owner) || !sim.CanSeePoint(sim.LocalTeam,c.Origin) ||
                !sim.CanSeePoint(sim.LocalTeam,c.Point) || c.Slot<1 || c.Slot>3)return;
            string clip=ArtClip(c.Owner,c.Slot);
            bool hit=c.Kind is FlashKind.Impact or FlashKind.Link;
            if(hit && SeenActor(c.Target) && !SameSide(c.Owner,c.Target))
            {
                var rig=performanceRigs?[c.Target];
                if(rig!=null)
                {
                    Vector3 from=Quaternion.Inverse(rig.transform.rotation)*Raised(c.Origin-c.Point,0);
                    float hold=c.Target==playerIndex || c.Owner==playerIndex?HitPause:0;
                    rig.React(from.normalized.x,hold);
                }
            }
            if(!(clip switch
            {
                "ram"=>c.Kind==FlashKind.Link,
                "binds" or "mire" or "poison_thorn"=>c.Kind==FlashKind.Control,
                "warcry"=>c.Kind==FlashKind.Cast,
                _=>false
            }))return;
            witnessedActions[actionCursor]=new SkillFlash{Cue=c,Tick=tick};
            actionCursor=(actionCursor+1)%witnessedActions.Length;
        }

        private void Pair(Duet effect,int a,int b,int subject,N2 point,uint tick)
        {
            if(!SeenActor(a) || !SeenActor(b) || !SeenActor(subject) || !SameSide(a,b) ||
                !sim.CanSeePoint(sim.LocalTeam,point))return;
            ref var glow=ref pairLights[(int)effect-1];
            if(glow.Effect!=Duet.None && tick-glow.Tick<15)return;
            glow=new PairLight{First=a,Second=b,Subject=subject,Point=point,Tick=tick,Effect=effect};
        }

        private void ReadDuets(uint tick)
        {
            if(!ReadOnlyView)
            {
                bool live=sim.PlayerAt(playerIndex).Alive;
                if(live && !arrived)entranceTick=tick;
                arrived=live;
            }
            for(int j=0;j<pairLights.Length;j++)
            {
                ref var f=ref pairLights[j];
                if(f.Effect!=Duet.None && (tick-f.Tick>=15 || !SeenActor(f.First) ||
                    !SeenActor(f.Second) || !SeenActor(f.Subject) || !sim.CanSeePoint(sim.LocalTeam,f.Point)))f=default;
            }
            for(int j=0;j<witnessedActions.Length;j++)
            {
                ref var trace=ref witnessedActions[j];
                ref var cue=ref trace.Cue;
                if(!cue.HasOrigin)continue;
                int a=cue.Owner,target=cue.Target;
                if(tick-trace.Tick>2*MatchMotion.TickRate || !TeamView.Refresh(sim,sim.LocalTeam,ref cue) ||
                    !cue.HasOrigin || !SeenActor(a) || !SeenActor(target))
                {trace=default;continue;}
                string clip=ArtClip(a,cue.Slot);
                if(clip=="ram")
                {
                    if(tick-trace.Tick>20){trace=default;continue;}
                    var point=sim.PlayerAt(target).Hero.Position;
                    for(int i=0;i<sim.HookVisualCount;i++)
                    {
                        if(!sim.TryHookVisual(i,sim.LocalTeam,out int owner,out var tip) ||
                            owner!=a || N2.DistanceSquared(tip,point)>.01f)continue;
                        for(int k=0;k<sim.KitFieldCount;k++)
                        {
                            if(!sim.KitFieldVisible(k,sim.LocalTeam) || !sim.KitFieldVortex(k) ||
                                !sim.KitFieldDealingDamage(k))continue;
                            int b=sim.KitFieldVisualOwner(k,sim.LocalTeam).Owner;
                            var field=sim.KitFieldAt(k);
                            if(!sim.CanSeePoint(sim.LocalTeam,field.Center) ||
                                N2.DistanceSquared(point,field.Center)>field.Radius*field.Radius)continue;
                            Pair(Duet.Capture,a,b,target,point,tick);
                        }
                    }
                    continue;
                }
                bool taunt=clip=="warcry";
                if(!taunt && (sim.VisualStatus(target)&Status.Root)==0){trace=default;continue;}
                for(int k=0;k<sim.SkillVisuals.Count;k++)
                {
                    var c=sim.SkillVisuals[k];
                    if(!c.HasOrigin || c.Target!=target || !SeenActor(c.Owner) ||
                        !TeamView.Refresh(sim,sim.LocalTeam,ref c) || !c.HasOrigin)continue;
                    string attack=ArtClip(c.Owner,c.Slot);
                    if(!taunt && attack is "bolt" or "chain" or "field" &&
                        c.Kind is FlashKind.Impact or FlashKind.Link)
                        Pair(Duet.Roots,a,c.Owner,target,c.Point,tick);
                    if(taunt && attack=="ward" && c.Kind==FlashKind.Shield)
                    {
                        for(int i=0;i<sim.PlayerCount;i++)
                            if(SeenActor(i) && !SameSide(a,i) && (sim.VisualStatus(i)&Status.Taunt)!=0 &&
                                N2.DistanceSquared(sim.PlayerAt(i).Hero.Position,cue.Point)<36f)
                            {Pair(Duet.Standard,a,c.Owner,target,c.Point,tick);break;}
                    }
                }
            }
            // Only a successful visible barrier qualifies. The fleeing actor
            // must be between the wolf and the obstacle, with Lada facing it.
            for(int j=0;j<sim.SkillVisuals.Count;j++)
            {
                var c=sim.SkillVisuals[j];
                if(c.Kind!=FlashKind.Zone || !c.HasOrigin || !SeenActor(c.Owner) ||
                    ArtClip(c.Owner,c.Slot)!="anvil" || !sim.CanSeePoint(sim.LocalTeam,c.Point))continue;
                for(int k=0;k<sim.MapBarrierCount;k++)
                {
                    var wall=sim.MapBarrierAt(k);
                    if(N2.DistanceSquared(wall.Position,c.Point)>.04f)continue;
                    for(int wolf=0;wolf<sim.PlayerCount;wolf++)
                    {
                        if(!SeenActor(wolf) || ArtClip(wolf,1)!="wolf_leap" || !SameSide(c.Owner,wolf))continue;
                        var h=sim.PlayerAt(wolf).Hero;
                        var forward=new N2(Mathf.Cos(h.Facing),Mathf.Sin(h.Facing));
                        for(int foe=0;foe<sim.PlayerCount;foe++)
                        {
                            if(!SeenActor(foe) || SameSide(c.Owner,foe))continue;
                            var p=sim.PlayerAt(foe).Hero.Position;
                            var chase=p-h.Position;var escape=wall.Position-p;
                            if(chase.LengthSquared()>36 || escape.LengthSquared()>16 ||
                                N2.Dot(forward,chase)<.7f*chase.Length() || N2.Dot(chase,escape)<=0)continue;
                            Pair(Duet.Pursuit,c.Owner,wolf,foe,wall.Position,tick);
                        }
                    }
                }
            }
        }

        private void DuetLight(uint tick,float extra)
        {
            if(!RichLight || CrowdedFight || !ArtMotion || !MotifRoom)return;
            if(!ReadOnlyView && epochBattleLevel>=3 && arrived && tick-entranceTick<38)
            {
                var p=proxies[playerIndex].transform.position;
                if(InShot(p))
                {
                    float t=(tick-entranceTick+extra)/38;
                    var dye=MasterworkTint(epochBattleArt);
                    dye.a=1f-t*t;
                    for(int j=0;j<5 && MotifRoom;j++)
                    {
                        float a=1.256637f*j+t*3.1f;
                        Motif(p+Heading17(a)*(.41f+.55f*t)+Vector3.up*(1.9f*t),
                            MasterworkCut(epochBattleArt,3),dye,.37f,a);
                    }
                }
            }
            for(int j=0;j<pairLights.Length && MotifRoom;j++)
            {
                var f=pairLights[j];
                if(f.Effect==Duet.None || tick-f.Tick>=15 || !SeenActor(f.First) ||
                    !SeenActor(f.Second) || !SeenActor(f.Subject) || !sim.CanSeePoint(sim.LocalTeam,f.Point))continue;
                float t=(tick-f.Tick+extra)/15f;
                var p=Raised(f.Point,.89f);
                if(!InShot(p))continue;
                var dye=MasterworkTint(actorArtKits[f.First].id);
                var light=MasterworkTint(actorArtKits[f.Second].id);
                dye.a=light.a=1f-t*t;
                if(f.Effect==Duet.Capture)
                {
                    Motif(p,Cut.Eclipse,light,1.12f-.41f*t,3*t);
                    for(int s=-1;s<=1;s+=2)
                        Motif(p+rayRight*s*(.61f-.39f*t),Cut.Obelisk,dye,.47f,s*1.57f);
                }
                else if(f.Effect==Duet.Roots)
                {
                    for(int s=-1;s<=1;s+=2)
                    {
                        var v=p+rayRight*s*.19f;
                        Motif(v,Cut.Vine,dye,.93f,s*.36f);
                        Motif(v+rayUp*(t-.5f),Cut.Bolt,light,.57f,s*.21f);
                    }
                }
                else if(f.Effect==Duet.Standard)
                {
                    Motif(p,Cut.Seal,dye,1.22f,0);
                    Motif(p,Cut.Corona,light,1.06f+.32f*t,.47f*t);
                    Motif(p+rayUp*.61f,Cut.Plume,dye,.59f,0);
                }
                else
                {
                    Motif(p,Cut.Wolf,light,1.1f+.27f*t,0);
                    for(int s=-1;s<=1;s+=2)
                        Motif(p+rayRight*s*.54f,Cut.Flame,dye,.58f,s*.57f);
                }
            }
        }
    }
}
