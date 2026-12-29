using Rubezh.Simulation;
using UnityEngine;
using Cut=Rubezh.Preview.ArenaSkillLight.Cut;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private SpireState finishingHeart;
        private float finaleAge;

        private void CrownLight(SpireState state,uint tick,Vector3 at,bool allied,int index)
        {
            // The final two structure markers are the cores (BuildJadeFortresses).
            bool core=index>=spires.Length-2;
            var lens=at+Vector3.up*(core?2.38f:3.08f);
            var team=allied?new Color(.31f,.81f,1f):new Color(1f,.45f,.13f);
            if(state.Fire>0f)
            {
                team.a=state.Fire;
                Motif(lens,Cut.Nova,team,.39f+.63f*state.Fire,.34f+.92f*state.Fire);
                if(RichLight)
                {
                    float lift=(1f-state.Fire)*.28f;
                    for(int s=-1;s<=1;s+=2)
                        Motif(lens+rayRight*s*(.42f+lift),Cut.Ray,team,.61f,s*(1.17f+lift));
                }
            }
            else if(state.Focus)
            {
                var heat=new Color(1f,.24f,.06f,.74f);
                for(int s=-1;s<=1;s+=2)
                    Motif(lens+rayRight*(s*.38f),Cut.Eclipse,heat,.57f,s>0?0:Mathf.PI);
            }
            if(!RichLight || !ArtMotion || state.Wear<=.6f || !MotifRoom)return;
            // Smoke rolls out of the worn stone. On the first hidden tick
            // the entire effect disappears with the observed health value.
            float wear=(state.Wear-.6f)*2.5f;
            for(int j=0;j<3;j++)
            {
                float t=((tick+(uint)(index*13+j*23))%72u)/72f;
                var dir=Heading17(index*.56f+j*2.39f);
                var center=at+dir*(.53f+.36f*t)+Vector3.up*(.84f+1.23f*t);
                float fade=4f*t*(1f-t);
                var soot=new Color(.29f,.22f,.17f,wear*fade*.76f);
                var crest=center+Vector3.up*(.61f+.49f*t)+rayRight*(.18f*t);
                if(TakeAccent(soot.a))
                {
                    var dx=rayRight*(.31f+.38f*t);
                    LightQuad(center-dx,center+dx,crest+dx,crest-dx,soot,soot,(int)Accent.Dust,0f,1f);
                }
                Motif(center,Cut.Flame,new Color(1f,.48f,.13f,wear*fade),.29f-.19f*t,-.28f);
            }
        }

        // Two separate materials in flight: cold splinters from a broken
        // barrier, tumbling masonry and copper when the foundation gives way.
        private void Rupture(Vector3 at,Color tint,float t,bool falling)
        {
            if(!ArtMotion || t>=1)return;
            int n=RichLight?(falling?13:7):2;
            for(int j=0;j<n && MotifRoom;j++)
            {
                float u=Mathf.Clamp01((t-(j%4)*.044f)*1.21f);
                if(u<=0 || u>=1)continue;
                float angle=j*2.39996f;
                var ray=Heading17(angle);
                float rise=falling?(.86f+.33f*(j%4)):1.62f;
                float lift=rise*(1f-u*u)+(falling?1.9f:1.04f)*u*(1f-u);
                var p=at+ray*(.49f+(1.17f+.29f*(j%3))*u)+Vector3.up*lift;
                var stone=j%3==0?new Color(.83f,.53f,.21f):new Color(.52f,.56f,.59f);
                var color=falling?Color.Lerp(stone,tint,.22f):tint;
                color.a=Mathf.Clamp01((1f-u)*3.2f);
                Motif(p,falling?Cut.Flint:Cut.Seal,color,.18f+.059f*(j%4),angle+u*5.61f);
            }
        }

        // A ribbon for each route. For opposing lanes, extinguish lamps
        // only for ruins previously observed by this team. Never query HP
        // of a hidden enemy tower or use its active GameObject flag.
        private void LivingGate(uint tick)
        {
            if(lanes==null || !lanes.HasThreeRoutes || CrowdedFight || !RichLight)return;
            var map=lanes.Objectives;
            for(int i=map.BuildingCount-1;i>=0;i--)
            {
                var core=map.BuildingAt(i);
                if(!core.IsCore || !CanInspectStructure(i,core) || core.Health<=0)continue;
                bool home=core.Team==sim.LocalTeam;
                var basePoint=Raised(core.Position,.08f);
                if(!InShot(basePoint))continue;
                float seconds=tick/(float)MatchMotion.TickRate;
                float threat=Mathf.Clamp01(1f-core.Health/Mathf.Max(1f,core.MaxHealth));
                float glow=.5f+.5f*Mathf.Sin(seconds*(2f+8f*threat));
                var bearing=home?new Color(.19f,.81f,1f):new Color(1f,.45f,.13f);
                var lens=basePoint+Vector3.up*2.35f;
                bearing.a=.44f+.32f*glow;
                for(int wheel=0;wheel<3 && MotifRoom;wheel++)
                {
                    float a=seconds*(.76f+threat*1.1f)+2.0944f*wheel;
                    var ray=Heading17(a);
                    var hub=lens+ray*.87f+Vector3.up*(.15f*Mathf.Sin(2*a));
                    Motif(hub,Cut.Mirror,bearing,.23f,a);
                    if(threat>.73f)
                    {
                        var spark=hub+ray*.31f+Vector3.down*(.37f+.26f*glow);
                        var chip=hub+ray*(.49f+.21f*glow)+Vector3.down*.18f;
                        Filament(lens,spark,bearing,.022f,.063f);
                        Filament(spark,chip,bearing,.063f,.014f);
                        Motif(chip,Cut.Flint,bearing,.25f,3.8f*a);
                    }
                }
                if(threat>.52f)
                {
                    Color hazard=new Color(1f,.57f,.17f,.85f*threat);
                    GroundLight(basePoint,hazard,2.38f,.46f+.42f*glow,Accent.Fault);
                    if(threat>.73f)LightColumn(basePoint,hazard,.74f,3.8f,.28f+.47f*glow);
                }
                for(int route=0;route<3;route++)
                {
                    int standing=0,total=0;
                    for(int j=0;j<map.BuildingCount;j++)
                    {
                        var tower=map.BuildingAt(j);
                        if(tower.Team!=core.Team || tower.IsCore || tower.Route!=route)continue;
                        total++;
                        if(home || CanInspectStructure(j,tower))
                        {if(tower.Health>0)standing++;}
                        else if(spires==null || j>=spires.Length || spires[j]?.Ruin!=true)standing++;
                    }
                    if(total==0)continue;
                    float integrity=standing/(float)total;
                    var post=basePoint+Vector3.right*((route-1)*1.73f)+Vector3.forward*(route==1?2.36f:1.55f);
                    var top=post+Vector3.up*(1.9f+.71f*integrity);
                    var paint=Color.Lerp(new Color(.41f,.19f,.12f),home?
                        new Color(.31f,.95f,1f):new Color(1f,.39f,.21f),integrity);
                    if(integrity<1f)
                    {
                        GroundLight(post,new Color(.87f,.52f,.25f,.76f),1.21f,.77f*(1-integrity),Accent.Fault);
                        float drift=Mathf.Repeat(.52f*seconds+.39f*route,1f);
                        var smoke=new Color(.27f,.24f,.21f,.53f*(1-integrity)*(1-drift));
                        var hub=post+Vector3.up*(.32f+drift*1.5f)+rayRight*.38f*drift;
                        var dx=rayRight*(.35f+.27f*drift);
                        var dy=rayUp*.61f;
                        LightQuad(hub-dx-dy,hub-dx+dy,hub+dx+dy,hub+dx-dy,smoke,smoke,(int)Accent.Dust);
                    }
                    Filament(post,top,new Color(.89f,.63f,.28f,.86f),.056f,.047f);
                    var seam=top;
                    for(int j=0;j<3;j++)
                    {
                        float a=seconds*3.3f+route-j*.92f;
                        var next=seam+new Vector3(.17f+.121f*integrity,.06f*Mathf.Sin(a)-.11f*(1f-integrity),.06f*Mathf.Cos(a));
                        var fringe=Vector3.up*(.15f+.09f*integrity);
                        float tear=(j==1?.11f:.045f)*(1f-integrity);
                        BrushStroke(seam-fringe,next-fringe,.21f-tear,paint,Stroke.Stone);
                        if(j==2 && integrity<1)
                            BrushStroke(next-fringe,next+rayRight*.11f-2f*fringe,.061f,paint,Stroke.Stone);
                        seam=next;
                    }
                    for(int j=0;j<standing;j++)Spark(top-Vector3.up*(.6f+.24f*j),paint,.127f);
                    if(standing==0)Motif(top,Cut.Flint,paint,.47f,1.52f);
                    else Motif(top,Cut.Seal,paint,.38f,0f);
                }
            }
        }

        // Cut to the confirmed visible core only after the outcome is final.
        // Never pan over terrain unseen by the local team.
        private bool longFinale,skipFinale;
        private const float HeartDuration=4.75f;

        private void DrawFinale(uint tick,MapSnapshot frame)
        {
            if(spires==null)return;
            if(frame!=null)
            {
                for(int j=0;j<frame.Entities.Length;j++)
                {
                    var e=frame.Entities[j];
                    if(e.Kind==MapEntityKind.Building && e.Variant==3 && e.Health==0 && (e.Flags&1)==0)
                        HeartBreak(e.Id,tick,Raised(e.Position,0f),e.Team==frame.Team);
                }
            }
            else if(lanes!=null)
            {
                for(int j=0;j<lanes.Objectives.BuildingCount;j++)
                {
                    var b=lanes.Objectives.BuildingAt(j);
                    if(b.IsCore && b.Health<=0)
                        HeartBreak(j,tick,Raised(b.Position,0f),b.Team==sim.LocalTeam);
                }
            }
        }

        private void HeartBreak(int index,uint tick,Vector3 at,bool allied)
        {
            if((uint)index>=(uint)spires.Length)return;
            var s=spires[index];
            if(s==null || s.Alive || !s.Known || s.Tick!=tick)return;
            if(finishingHeart!=s)
            {
                if(s.Collapse<=0)return;
                finishingHeart=s;
                finaleAge=0;

                longFinale=projectedQa==null && sim!=null && !ReadOnlyView && !qaStressScene &&
                    sim.Expedition==null && practice==null && showFilms && RichLight && ArtMotion && lanes!=null &&
                    sim.FinalResult?.CoreDestroyed==true && index<lanes.Objectives.BuildingCount &&
                    CanInspectStructure(index,lanes.Objectives.BuildingAt(index));
            }
            float t=finaleAge/(longFinale?HeartDuration:1.5f);
            if(!matchPaused && !playbackPaused)finaleAge+=Time.unscaledDeltaTime;
            if(skipFinale || t>=1)return;
            if(longFinale)FrameBrokenCore(at,t);
            if(!InShot(at))return;
            // The slow crack phase holds the masonry in place. Start the
            // flying rubble only once the shock wave is released.
            if(s.Collapse>0 && (!longFinale || t>=.27f))FractureLight(index,tick,at,allied);
            Impulse(at,1f,t*5.8f);
            var tint=allied?new Color(.36f,.81f,1f):new Color(1f,.51f,.11f);
            if(!longFinale){CoreBurst(at,tint,t);return;}
            if(t<.27f)
            {
                float v=t/.27f;
                var crown=at+Vector3.up*2.35f;
                for(int j=0;j<7;j++)
                {
                    var spur=Heading17(j*2.39996f);
                    var crack=crown+spur*(v*.68f)+Vector3.down*(v*(j%3+.85f)*.46f);
                    Filament(crown,crack,tint,.036f+.056f*v,.022f);
                    if(v>.41f)Filament(crack,crack+spur*.27f+Vector3.down*(.68f*v),tint,.057f,.01f);
                }
                Spark(crown,Color.Lerp(tint,Color.white,v*v),.34f+v*v*1.14f);
                return;
            }
            float u=(t-.27f)/.73f;
            CoreBurst(at,tint,u);
            if(!RichLight)return;
            // Each piece follows a ballistic arc to the flagstones. The
            // shock front runs ahead of the heavy pieces and fades first.
            float front=1f-(1f-u)*(1f-u)*(1f-u);
            var shock=tint;
            shock.a=.74f*(1f-u);
            Ripple(at,9.1f*front,shock);
            Ripple(at,7.63f*front,shock);
            for(int j=0;j<18 && roomForLight;j++)
            {
                float v=Mathf.Clamp01((u-.021f*(j%6))*(1f+.11f*(j%4)));
                if(v<=0 || v>=1)continue;
                float phi=j*2.39996f;
                float rad=(2.6f+.54f*(j%6))*v;
                float h=2.2f*(1-v*v)+v*(1f-v)*(2.9f+.91f*(j%5));
                var p=at+Heading17(phi)*rad+Vector3.up*h;
                var light=Color.Lerp(tint,Sunlight,(j%4)*.24f);
                light.a=Mathf.Clamp01(5f*(1f-v));
                float turn=phi+v*(5f+.45f*(j%7));
                var tip=rayRight*Mathf.Cos(turn)+rayUp*Mathf.Sin(turn);
                Shard(p,tip*(.29f+.074f*(j%4)),.13f+.033f*(j%3),light);
                if(j%3==0)Spark(p,light,.17f);
            }
        }

        private void CoreBurst(Vector3 at,Color tint,float t)
        {
            float fade=(1f-t)*(1f-t);
            float front=1f-fade;
            tint.a=1f-t;
            var jewel=at+Vector3.up*(2.37f-.72f*front);
            Motif(jewel,Cut.Nova,tint,1.39f+.74f*front,.61f*front);
            LightColumn(at,tint,1.41f-.86f*front,2.7f+2.42f*front,.79f*fade);
            GroundLight(at,tint,1.7f+1.68f*front,.91f*fade,Accent.Fault);
            if(!RichLight || !ArtMotion)return;
            DebrisWake(at,tint,t,2.54f);
            int n=ArtTier>1?12:6;
            for(int j=0;j<n && MotifRoom;j++)
            {
                float angle=j*6.283185f/n+front*.37f;
                var p=at+Heading17(angle)*(.24f+2.13f*front);
                p+=Vector3.up*(2.21f*(1f-t*t)+(j%3-1)*front*.56f);
                if(p.y<.14f)continue;
                Motif(p,j%2==0?Cut.Plume:Cut.Seal,tint,.44f-.19f*front,angle+front*2.51f);
            }
        }
    }
}
