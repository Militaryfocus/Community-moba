using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using N2=System.Numerics.Vector2;
using FlashKind=Rubezh.Simulation.OfflineSkirmish.SkillVisualKind;

namespace Rubezh.Preview
{
    // One dynamic batch, no GameObject per spark. Geometry is rebuilt from the
    // current visible state; pooled projectiles never inherit a previous tail.
    public sealed partial class SkirmishView
    {
        public Material jadeRadiance;
        private Mesh raysMesh;
        private const int MaxQuads=384;
        private readonly List<Vector3> rayVertices=new List<Vector3>(4*MaxQuads);
        private readonly List<Vector3> rayCoords=new List<Vector3>(4*MaxQuads);
        private readonly List<Color32> rayColors=new List<Color32>(4*MaxQuads);
        private readonly List<int> rayIndices=new List<int>(6*MaxQuads);
        private BrushZone[] lightGroves;
        private readonly uint[] slashTicks=new uint[10];
        private readonly float[] slashYaw=new float[10];
        private readonly bool[] slashHeavy=new bool[10];
        private Vector3 rayRight,rayUp,rayEye;
        private int quadLimit;
        private bool roomForLight=>rayVertices.Count<quadLimit*4;

        private static Vector3 Raised(N2 p,float y)=>new Vector3(p.X,y,p.Y);
        private static Vector3 Heading17(float angle)=>new Vector3(Mathf.Cos(angle),0f,Mathf.Sin(angle));
        private bool InShot(Vector3 p)
        {
            var v=battleCamera.WorldToViewportPoint(p);
            return v.z>0f && v.x>-.14f && v.x<1.14f && v.y>-.24f && v.y<1.24f;
        }
        private void LightQuad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 start,Color32 end,
            int shape=0,float u=-1f,float v=1f)
        {
            if(!roomForLight)return;
            int k=rayVertices.Count;
            rayVertices.Add(a);rayVertices.Add(b);rayVertices.Add(c);rayVertices.Add(d);
            rayCoords.Add(new Vector3(u,-1,shape));rayCoords.Add(new Vector3(u,1,shape));
            rayCoords.Add(new Vector3(v,1,shape));rayCoords.Add(new Vector3(v,-1,shape));
            rayColors.Add(start);rayColors.Add(start);rayColors.Add(end);rayColors.Add(end);
            rayIndices.Add(k);rayIndices.Add(k+1);rayIndices.Add(k+2);
            rayIndices.Add(k);rayIndices.Add(k+2);rayIndices.Add(k+3);
        }
        private void Spark(Vector3 p,Color color,float radius,float height=1f)
        {
            var x=rayRight*radius;var y=rayUp*(radius*height);
            LightQuad(p-x-y,p-x+y,p+x+y,p+x-y,color,color);
        }
        private void Filament(Vector3 from,Vector3 to,Color color,float r,float end)
        {
            var side=Vector3.Cross(to-from,rayEye);
            if(side.sqrMagnitude<.000001f)return;
            side.Normalize();
            LightQuad(from-side*r,from+side*r,to+side*end,to-side*end,color,color,1,0f,1f);
        }
        private void Comet(Vector3 center,Vector3 direction,Color color,float span)
        {
            if(!InShot(center))return;
            color.a=.68f;
            Filament(center-direction*span,center+direction*.10f,color,.016f,.21f);
            Spark(center,color,.44f);
            if(!RichLight)return;
            var flank=Vector3.Cross(direction,rayEye).normalized;
            color.a=.52f;
            for(int j=-1;j<=1;j+=2)
            {
                var off=flank*(.14f*j);
                Filament(center-direction*(span*.84f)+off,center+off*.4f,color,.012f,.056f);
                Spark(center+off-direction*(span*(.61f+.17f*j)),color,.079f);
            }
        }

        // Strike orientation comes from a witnessed contact or a received
        // attack time. It does not contain a target ID or a hidden endpoint.
        private void Sweep(Vector3 center,float angle,float t,bool heavy,Color shade,int parity)
        {
            if(t<0 || t>=1 || !InShot(center))return;
            int steps=RichLight?10:5;
            float sign=parity%2==0?1f:-1f;
            float phase=t*(2-t);
            float reach=(heavy?1.37f:1.04f)*(.76f+.24f*phase);
            Vector3 a=default,b=default;
            Color previous=default;
            for(int j=0;j<=steps && roomForLight;j++)
            {
                float f=(float)j/steps;
                float w=phase*1.52f+f*.95f-1.42f;
                var forward=Heading17(angle+sign*w*(heavy?1.86f:1.52f));
                var axis=forward*.83f+Vector3.up*(heavy?.57f:.37f);
                var p=center+forward*reach+Vector3.up*(1.02f-.38f*w);
                var breadth=axis*((.025f+.23f*f)*(.76f+.24f*(1-t)));
                var color=Color.Lerp(shade,Color.white,f*f*.65f);
                color.a=(1-t)*(.11f+.76f*f);
                if(j>0)LightQuad(a,b,p+breadth,p-breadth,previous,color,1,(j-1f)/steps,f);
                a=p-breadth;b=p+breadth;previous=color;
                if(j==steps)Spark(p,color,.13f+.09f*(1-t));
            }
        }

        private void Scatter(Vector3 center,Color shade,float t,bool ascending,int seed)
        {
            if(t<0f||t>=1f||!InShot(center))return;
            float fade=(1f-t)*(1f-t);
            shade.a=.73f*fade;
            Spark(center,shade,.24f+.52f*fade);
            int count=RichLight?9:4;
            for(int k=0;k<count && roomForLight;k++)
            {
                float phase=seed*.61f+k*2.39996f;
                float strength=.63f+.14f*(k%4);
                var radial=Heading17(phase);
                var speed=radial*strength+Vector3.up*(1.3f+.47f*(k%3));
                Vector3 p;
                if(ascending)
                {
                    p=center+radial*(strength*(.68f-.43f*t))+Vector3.up*(strength*1.66f*t);
                    speed=Vector3.up;
                }
                else
                {
                    p=center+speed*t-Vector3.up*(2.14f*t*t);
                    speed-=Vector3.up*(4.28f*t);
                }
                if(p.y<.03f)continue;
                var c=Color.Lerp(shade,Color.white,.16f*(k%4));c.a=fade;
                Filament(p-speed*.13f,p,c,.012f,.062f*strength);
                if(RichLight)Spark(p,c,.072f);
            }
        }

        private void ArcLink(Vector3 a,Vector3 b,Color tint,float t,bool dash)
        {
            var line=b-a;
            if(t<0f||t>=1f||line.sqrMagnitude<.015f)return;
            var side=Vector3.Cross(line,rayEye).normalized;
            int n=RichLight?9:5;
            var last=a;
            for(int k=1;k<=n;k++)
            {
                float f=(float)k/n;
                float jitter=dash?.08f:Mathf.Sin(k*73.65f+Mathf.Floor(t*6f))*.23f;
                var p=a+line*f+(side*jitter+Vector3.up*(dash?.11f:.32f))*(4*f*(1f-f));
                tint.a=(1-t)*.87f;
                Filament(last,p,tint,dash?.16f:.067f,dash?.15f:.072f);
                if(!dash && RichLight && k%2==0)Spark(p,tint,.085f);
                last=p;
            }
        }

        private void Glimmer(OfflineSkirmish.SkillVisualCue cue,Color shade,float age,bool lineSafe)
        {
            if(age<0||age>=15f)return;
            bool ascending=cue.Kind==FlashKind.Heal||cue.Kind==FlashKind.Shield;
            if(ascending)shade=cue.Kind==FlashKind.Heal?new Color(.23f,1f,.53f):new Color(.25f,.76f,1f);
            bool line=cue.Kind==FlashKind.Link || cue.Kind==FlashKind.Dash || ascending;
            var point=Raised(cue.Point,ascending?.19f:.72f);
            if(!InShot(point)&&(!lineSafe||!line||!InShot(Raised(cue.Origin,.88f))))return;
            if(line && lineSafe)ArcLink(Raised(cue.Origin,.85f),point,shade,age/10f,cue.Kind==FlashKind.Dash);
            if(cue.Kind==FlashKind.Impact||cue.Kind==FlashKind.Link||ascending)
                Scatter(point,shade,age/15f,ascending,cue.Slot+cue.Target);
        }

        // A ground ripple takes a single quad at either quality level.
        // Its radius is purely decorative and never represents cast range.
        private void Ripple(Vector3 center,float radius,Color shade)
        {
            var x=Vector3.right*radius;
            var z=Vector3.forward*radius;
            center.y=.038f;
            LightQuad(center-x-z,center-x+z,center+x+z,center+x-z,shade,shade,3);
        }

        private void ContactLight(Vector3 at,float t,float force,bool hostile,bool lethal)
        {
            if(t<0f || t>=1f || !InShot(at))return;
            float fade=(1f-t)*(1f-t);
            var tint=hostile?new Color(1f,.66f,.19f):new Color(1f,.27f,.15f);
            float strength=lethal?1f:.38f+.62f*force;
            var center=at+Vector3.up*(lethal?.45f:.84f);
            tint.a=fade*strength;
            Spark(center,Color.Lerp(tint,new Color(1f,.96f,.79f,tint.a),.59f),
                (.25f+.42f*strength)*(.52f+.48f*fade),1.2f);
            Ripple(at,(.28f+(lethal?1.56f:1.04f)*(1f-fade))*(.64f+.36f*strength),tint);
            if(!RichLight)return;
            int bits=lethal?6:3;
            for(int j=0;j<bits;j++)
            {
                var outwards=Heading17(j*(2f*Mathf.PI/bits)+.69f);
                var edge=center+outwards*((.15f+.81f*t)*strength)+Vector3.up*((j%2==0?.67f:1.43f)-1.96f*t)*t;
                if(edge.y>.02f)Filament(edge-outwards*(.24f*fade),edge,tint,.055f,.008f);
            }
        }

        private void RecallLight(Vector3 at,float phase)
        {
            if(phase<0f || !InShot(at))return;
            float power=Mathf.Clamp01(phase*9f);
            float radius=.95f-.33f*phase;
            var tint=new Color(.18f,.89f,1f,power*(.45f+.35f*phase));
            Ripple(at,radius*1.52f,tint);
            int motes=RichLight?8:3;
            for(int j=0;j<motes;j++)
            {
                float t=Mathf.Repeat(phase*3f+j/(float)motes,1f);
                var heading=Heading17(phase*12.56637f+j*2.39996f);
                var p=at+heading*(radius*(1f-.62f*t))+Vector3.up*(.08f+t*1.96f);
                tint.a=power*4f*t*(1f-t);
                Spark(p,tint,.067f+.073f*phase,1.52f);
                if(RichLight)Filament(p-heading*.05f-Vector3.up*.39f,p,tint,.009f,.039f);
            }
        }

        private void FightLight()
        {
            uint tick=sim.TickIndex;
            float extra=playbackPaused||sim.Ended?0f:Mathf.Clamp01((float)timeBank*MatchMotion.TickRate);
            // Submit the confirmed contacts first. Even ten simultaneous
            // hits fit before the more expensive trails and ambient motes.
            if(!ReadOnlyView && sim.PlayerAt(playerIndex).Alive && proxies[playerIndex].activeInHierarchy)
            {
                var state=sim.RecallStatus(playerIndex);
                RecallLight(proxies[playerIndex].transform.position,
                    ArenaPresentation.RecallPhase(tick,state.End,state.Duration,extra));
            }
            for(int i=0;i<proxies.Length;i++)
            {
                if(impactTicks[i]==0 || tick-impactTicks[i]>=10 || !proxies[i].activeInHierarchy)continue;
                var actor=sim.PlayerAt(i);
                if(!(actor.Alive?sim.CanSeeHero(sim.LocalTeam,i):sim.CanSeeCorpse(sim.LocalTeam,i)) ||
                    (sim.UsesTeamVision&&!sim.CanSeePoint(sim.LocalTeam,contactPoints[i])))continue;
                ContactLight(Raised(contactPoints[i],0f),(tick-impactTicks[i]+extra)/10f,
                    contactForce[i],actor.Hero.Spec.Team!=sim.LocalTeam,!actor.Alive);
            }
            for(int i=0;i<proxies.Length && i<slashTicks.Length;i++)
            {
                if(slashTicks[i]==0||tick-slashTicks[i]>9)continue;
                if(!sim.PlayerAt(i).Alive||!proxies[i].activeInHierarchy||!sim.CanSeeHero(sim.LocalTeam,i))
                {slashTicks[i]=0;continue;}
                Sweep(proxies[i].transform.position,slashYaw[i],(tick-slashTicks[i]+extra)/9f,
                    slashHeavy[i],SkillColor(i),(int)slashTicks[i]+i);
            }
            for(int j=0;j<sim.KitProjectileCount && roomForLight;j++)
            {
                if(!sim.KitProjectileVisible(j,sim.LocalTeam)||sim.KitProjectileIsHook(j))continue;
                var bolt=sim.KitProjectileAt(j);
                var visual=sim.KitProjectileVisualOwner(j,sim.LocalTeam);
                var shade=Color.Lerp(SkillColor(visual.Owner),visual.Hostile?Red:Blue,.45f);
                float span=1.15f;
                if(visual.Hostile && sim.UsesTeamVision &&
                    !sim.CanSeePoint(sim.LocalTeam,bolt.Position-bolt.Direction*span))span=.16f;
                Comet(Raised(bolt.Position,.9f),Raised(bolt.Direction,0f),shade,span);
            }
            if(lanes!=null)
                for(int j=0;j<lanes.Objectives.BuildingCount && roomForLight;j++)
                {
                    if(!lanes.TryDefenseImpact(j,out uint shot,out N2 hit))continue;
                    var b=lanes.Objectives.BuildingAt(j);
                    var a=Raised(b.Position,b.IsCore?2.38f:3.08f);
                    a.z-=(b.IsCore?.06f:.15f)*lanes.KitBuildingRadius(j);
                    var target=Raised(hit,.6f);
                    var tint=b.Team==sim.LocalTeam?new Color(.53f,.84f,1f):new Color(1f,.42f,.09f);
                    float t=(tick-shot+extra)/9f;
                    var direction=(target-a).normalized;
                    Comet(Vector3.Lerp(a,target,Mathf.Clamp01(t*1.45f)),direction,tint,Mathf.Min(1.1f,t*5));
                    if(t>.55f)Scatter(target,tint,(t-.55f)/.5f,false,j);
                }
            for(int i=skillFlashes.Count-1;i>=0 && roomForLight;i--)
            {
                var flash=skillFlashes[i];var cue=flash.Cue;
                float age=tick-flash.Tick+extra;
                if(age>=15f || !sim.CanSeePoint(sim.LocalTeam,cue.Point) ||
                    (cue.Target>=0 && !sim.CanSeeHero(sim.LocalTeam,cue.Target)))continue;
                bool lineSafe=cue.HasOrigin && cue.Owner>=0 && sim.CanSeeHero(sim.LocalTeam,cue.Owner) &&
                    sim.CanSeePoint(sim.LocalTeam,cue.Origin);
                Glimmer(cue,lineSafe?SkillColor(cue.Owner):Color.white,age,lineSafe);
            }
        }

        private void NetworkLight(MapSnapshot frame)
        {
            float extra=Mathf.Clamp((Time.unscaledTime-projectedAt)*MatchMotion.TickRate,0f,3f);
            if(frame.RecallEnd>frame.Tick && projectedActors.TryGetValue((MapEntityKind.Hero,frame.Seat),out var local)
                && local.activeInHierarchy)
                RecallLight(local.transform.position,ArenaPresentation.RecallPhase(
                    frame.Tick,frame.RecallEnd,frame.RecallDuration,extra));
            foreach(var e in frame.Entities)
            {
                if(!roomForLight)break;
                if(e.Kind!=MapEntityKind.Hero && e.Kind!=MapEntityKind.Projectile)continue;
                if(!projectedActors.TryGetValue((e.Kind,e.Id),out var root) || !root.activeInHierarchy)continue;
                var shade=e.Team==frame.Team?Blue:Red;
                if(e.Kind==MapEntityKind.Projectile)
                    Comet(root.transform.position,Heading17(e.Facing),shade,.68f);
                else if(e.AttackAt!=0 && e.Health>0 && frame.Tick-e.AttackAt<9)
                    Sweep(root.transform.position,e.Facing,(frame.Tick-e.AttackAt+extra)/9f,false,shade,e.Id);
            }
            // Only replay already witnessed points, never extrapolate a hidden
            // attacker from historical events or synthesize an origin.
            for(int i=frame.Effects.Length-1;i>=0 && roomForLight;i--)
            {
                var e=frame.Effects[i];
                float age=frame.Tick-e.Tick+extra;
                if(age>=15f)continue;
                var cue=e.Cue;
                if(cue.Target>=0 && !projectedActors.ContainsKey((MapEntityKind.Hero,cue.Target)))continue;
                bool known=cue.Owner>=0 && cue.HasOrigin && projectedActors.ContainsKey((MapEntityKind.Hero,cue.Owner));
                Glimmer(cue,known?(cue.Owner==frame.Seat?BattleHud.Cyan:BattleHud.Amber):Color.white,age,known);
            }
        }

        // Shafts, windborne flecks and fireflies use only fixed grove
        // locations. Neither path nor brightness reacts to a concealed actor.
        private void GroveLight(float time)
        {
            if(lightGroves==null || !RichLight)return;
            int shown=0;
            for(int i=0;i<lightGroves.Length && shown<5 && roomForLight;i++)
            {
                var bush=lightGroves[i];
                var center=new Vector3(bush.pos[0],.65f,bush.pos[1]);
                if(!InShot(center))continue;
                shown++;
                float phase=2.39996f*i;
                var x=new Vector3(1,0,0);
                if(i%3!=1)
                {
                    float wind=Mathf.Sin(phase+time*.41f);
                    var root=center+new Vector3(.28f*wind,-.57f,.73f);
                    var top=root+new Vector3(-1.6f+.13f*wind,3.8f,.94f);
                    for(int j=0;j<2;j++)
                    {
                        var offset=x*j*.60f;
                        float span=j==0?.68f:.17f;
                        var c=new Color(1f,.88f,.53f,(j==0?.041f:.026f)*(.84f+.13f*wind));
                        LightQuad(root+offset-x*span,top+offset-x*span*.42f,
                            top+offset+x*span*.42f,root+offset+x*span,c,c,2);
                    }
                }
                for(int j=0;j<6 && roomForLight;j++)
                {
                    float a=phase+j*2.39f,cycle=a+time*(.46f+.06f*(j%3));
                    var spot=center+new Vector3(Mathf.Sin(cycle)*bush.radii[0]*.97f,
                        .25f+Mathf.Sin(cycle*1.72f)*.38f,Mathf.Cos(cycle*.88f+a)*bush.radii[1]*.92f);
                    float pulse=Mathf.Max(0f,Mathf.Sin(a+time*1.56f));
                    var glow=j%3==0?new Color(.49f,1f,.86f):new Color(1f,.82f,.24f);
                    glow.a=.13f+.67f*pulse*pulse;
                    Spark(spot,glow,.038f+.037f*pulse,1.3f);
                    glow.a*=.19f;
                    Spark(spot,glow,.17f);
                }
            }
        }

        private bool RichLight=>!mobileSurfaceReduced && !lightPressure;
        private void DrawRadiance()
        {
            if(jadeRadiance==null || battleCamera==null || academy!=null)return;
            var frame=projectedQa!=null?projectedPlayback.Current:null;
            if(projectedQa!=null ? frame==null || frame.Ended : sim==null || sim.Ended || proxies==null)return;
            rayVertices.Clear();rayColors.Clear();rayCoords.Clear();rayIndices.Clear();
            quadLimit=RichLight?MaxQuads:96;
            var lens=battleCamera.transform;
            rayRight=lens.right;rayUp=lens.up;rayEye=lens.forward;
            if(frame!=null)NetworkLight(frame);
            else FightLight();
            GroveLight((frame!=null?frame.Tick:sim.TickIndex)/(float)MatchMotion.TickRate);
            if(rayVertices.Count==0)return;
            if(raysMesh==null)
            {
                raysMesh=new Mesh{name="Jade sparks and light"};
                raysMesh.MarkDynamic();
            }
            raysMesh.Clear();
            raysMesh.SetVertices(rayVertices);
            raysMesh.SetColors(rayColors);
            raysMesh.SetUVs(0,rayCoords);
            raysMesh.SetTriangles(rayIndices,0,true);
            Graphics.DrawMesh(raysMesh,Matrix4x4.identity,jadeRadiance,0,battleCamera,0,null,
                ShadowCastingMode.Off,false,null,LightProbeUsage.Off);
        }
    }
}
