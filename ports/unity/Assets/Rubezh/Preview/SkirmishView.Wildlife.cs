using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Material jadeFauna;
        public Vector4 jadePools;
        private static readonly int WildShockId=Shader.PropertyToID("_WildShock");
        private static readonly int WildWakeId=Shader.PropertyToID("_WildWake");
        private readonly WildTracks.Step[] wildSteps=new WildTracks.Step[WildTracks.Seats];
        private readonly WildTracks.Perch[] wildPerches=new WildTracks.Perch[WildTracks.Groves];
        private int wildObserver=-1,wildTeam,wildLimit,wildSeen;
        private bool wildPlayback;
        private Mesh wildMesh;
        private const int WildCapacity=512*3;
        private readonly List<Vector3> wildPoints=new List<Vector3>(WildCapacity);
        private readonly List<Color32> wildDyes=new List<Color32>(WildCapacity);
        private readonly List<Vector2> wildMask=new List<Vector2>(WildCapacity);
        private readonly List<int> wildOrder=new List<int>(WildCapacity);

        private void ForgetWildlife()
        {
            if(wildObserver<0)return;
            wildObserver=-1;
            System.Array.Clear(wildSteps,0,wildSteps.Length);
            System.Array.Clear(wildPerches,0,wildPerches.Length);
            Shader.SetGlobalVector(WildShockId,Vector4.zero);
            Shader.SetGlobalVector(WildWakeId,Vector4.zero);
        }

        private void DisposeWildlife()
        {
            ForgetWildlife();
            if(wildMesh!=null)Destroy(wildMesh);
        }

        private void WildFace(Vector3 a,Vector3 b,Vector3 c,Color x,Color y,Color z,bool wet=false)
        {
            int k=wildPoints.Count;
            if(k+3>wildLimit)return;
            wildPoints.Add(a);wildPoints.Add(b);wildPoints.Add(c);
            wildDyes.Add(x);wildDyes.Add(y);wildDyes.Add(z);
            var mask=new Vector2(wet?1:0,0);
            wildMask.Add(mask);wildMask.Add(mask);wildMask.Add(mask);
            wildOrder.Add(k);wildOrder.Add(k+1);wildOrder.Add(k+2);
        }

        // Broken opposing crescents, thin at both ends. Water coverage
        // clips them against the real cut-outs between stones at the bank.
        private void WaterBreak(Vector3 center,float t,float strength,bool jet)
        {
            if(t<0 || t>=1 || wildPoints.Count>=wildLimit)return;
            center.y=-.027f;
            float radius=.19f+strength*(.23f+.95f*t);
            var white=new Color(.83f,.99f,.94f,(1-t)*.83f*strength);
            var blue=new Color(.36f,.81f,.89f,white.a*.59f);
            var fade=new Color(.33f,.92f,.98f,0f);
            int steps=ArtTier==3?9:ArtTier==2?7:4;
            if(wildPoints.Count+12*(steps-1)>wildLimit)return;
            for(int j=0;j<2;j++)
            {
                float phase=.52f+Mathf.PI*j+.41f*t;
                float span=(j==0?1f:.90f)*radius;
                var prev=center+Heading17(phase)*span;
                var inner=prev;
                for(int k=1;k<=steps;k++)
                {
                    float f=k/(float)steps;
                    var d=Heading17(phase+2.52f*f);
                    var next=center+d*(span*(1+.029f*Mathf.Sin(10*f+j)));
                    var lip=next-d*(.097f*strength*(4*f*(1-f)));
                    if(k>1)WildFace(prev,inner,next,white,fade,k==steps?fade:white,true);
                    if(k<steps)WildFace(next,inner,lip,white,fade,fade,true);
                    prev=next;inner=lip;
                }
            }
            if(!jet)return;
            // Flat, irregular water shards travel on short ballistic arcs.
            for(int j=0;j<(ArtTier==3?11:6);j++)
            {
                float age=t*(1.11f+.13f*(j%3));
                if(age>=1)continue;
                var d=Heading17(j*2.39996f);
                float h=.37f+.16f*(j%4);
                var p=center+d*(age*radius+.15f)+Vector3.up*(4*h*age*(1-age));
                var edge=new Vector3(d.z,0,-d.x)*(.046f*strength);
                var tail=d*.065f+Vector3.up*(.23f*(1-2*age));
                WildFace(p-edge*.5f,p+tail,p+edge,blue,white,fade,true);
            }
        }

        private void Shoal(float x,float z,float time,int sign)
        {
            var origin=new Vector3(x,-.045f,z);
            if(!InShot(origin))return;
            int count=ArtTier==3?5:3;
            for(int i=0;i<count && wildPoints.Count+24<=wildLimit;i++)
            {
                float phase=time*(.39f+.045f*i)*sign+i*.81f;
                float weave=Mathf.Sin(phase*3.1f+i);
                var dir=Heading17(phase);
                var at=origin+dir*(1.32f+.23f*i+.14f*weave);
                var along=new Vector3(-dir.z,0,dir.x)*sign;
                var nose=at+along*.22f;
                var tail=at-along*.21f+dir*(.041f*weave);
                var fin=tail-along*.141f+dir*(.069f*Mathf.Sin(phase*26));
                var shadow=new Color(.044f,.19f,.24f,.52f);
                var glint=sign>0 ? new Color(.78f,.77f,.41f,.59f) : new Color(.58f,.91f,.86f,.55f);
                var flank=new Color(.24f,.54f,.56f,.31f);
                var offset=new Vector3(-.052f,0,.074f);
                for(int j=-1;j<=1;j+=2)
                {
                    var side=at+dir*(.083f*j);
                    WildFace(nose+offset,side+offset,tail+offset,shadow,shadow,shadow,true);
                    WildFace(nose,side,at,flank,shadow,glint,true);
                    WildFace(at,side,tail,glint,flank,shadow,true);
                    WildFace(tail,fin+dir*(.091f*j),fin+along*.045f,shadow,glint,flank,true);
                }
            }
        }

        // Asymmetric, folding wings. Leading edges stay lit through each
        // stroke, with separate swallow tails and scalloped butterfly wingtips.
        private void Wings(Vector3 at,Vector3 f,float flap,float opacity,bool bird,int seed)
        {
            if(wildPoints.Count+(bird?45:30)>wildLimit)return;
            var side=new Vector3(f.z,0,-f.x);
            var ink=new Color(.095f,.18f,.24f,opacity);
            var back=bird ? new Color(.23f,.38f,.46f,opacity) : new Color(.69f,.31f,.13f,opacity);
            var gold=bird ? new Color(.81f,.86f,.8f,opacity) :
                seed%2==0?new Color(.98f,.79f,.31f,opacity):new Color(.36f,.88f,.95f,opacity);
            float span=bird?.395f:.14f;
            var head=at+f*(.45f*span);
            var neck=at+f*(.30f*span)+Vector3.up*(.15f*span);
            var chest=at-Vector3.up*(span*.09f);
            if(bird)
            {
                var grey=new Color(.18f,.28f,.42f,opacity);
                var bill=new Color(.94f,.65f,.29f,opacity);
                var beak=head+f*(span*.24f);
                WildFace(neck,head+side*(.14f*span),head-side*(.14f*span),grey,ink,ink);
                WildFace(head+side*(.14f*span),head-side*(.14f*span),beak,ink,ink,bill);
                WildFace(beak,neck,head+side*(.14f*span),bill,grey,ink);
            }
            var tail=at-f*(.49f*span);
            for(int j=-1;j<=1;j+=2)
            {
                var outwards=side*j;
                var fold=(outwards*(1-.38f*flap*flap)+Vector3.up*flap*.83f)*span;
                var joint=at+fold*.48f+Vector3.up*(span*.16f)+f*(span*.23f);
                var wrist=joint-f*(span*.59f);
                var tip=at+fold+f*((bird?-.28f:.46f)*span);
                var edge=bird?ink:gold;
                WildFace(head,joint,wrist,ink,gold,back);
                WildFace(wrist,head,tail,back,ink,ink);
                WildFace(wrist,joint,tip,back,gold,edge);
                var fork=bird?tail-f*(.28f*span)+outwards*(.17f*span):tip-f*(.91f*span);
                WildFace(wrist,tail,fork,back,ink,edge);
                if(bird)
                {
                    var shoulder=at+outwards*.044f;
                    WildFace(shoulder,neck,tail,gold,ink,ink);
                    WildFace(shoulder,chest,head,back,ink,gold);
                }
                else WildFace(wrist,tip,fork,back,ink,gold);
            }
        }

        private void Copse(int i,Vector3 center,uint tick,float extra,float time,WildTracks.Step subject)
        {
            float phase=i*2.39996f;
            float dx=center.x-subject.X,dz=center.z-subject.Z;
            float flight=wildPerches[i].Flight(tick,subject.Valid,dx*dx+dz*dz);
            if(flight>=0 && flight<1)
            {
                for(int j=0;j<2;j++)
                {
                    float t=(flight+extra/48f-.095f*j)*(1+.12f*j);
                    if(t<0 || t>=1)continue;
                    var forward=Heading17(phase+.42f*j+.21f*t);
                    var at=center+forward*(.61f+3.89f*t)+Vector3.up*(.38f+3.55f*t-1.11f*t*t);
                    float fade=Mathf.Clamp01(5*(1-t));
                    Wings(at,forward,Mathf.Sin(t*54),fade,true,i);
                }
            }
            float wing=time*.95f+phase;
            var orbit=Heading17(wing);
            var bud=center+orbit*1.23f+Vector3.up*(.66f+.18f*Mathf.Sin(wing*2.7f));
            Wings(bud,new Vector3(-orbit.z,0,orbit.x),Mathf.Sin(17*wing),.85f,false,i);

            for(int j=0;j<ArtTier*4 && wildPoints.Count+6<=wildLimit;j++)
            {
                float seed=phase+j*2.39996f;
                float age=Mathf.Repeat(seed+time*(.21f+.017f*(j%4)),1f);
                float fade=Mathf.Clamp01(6f*age*(1-age));
                var d=Heading17(seed+time*.42f);
                var p=center+d*(.57f+1.57f*age)+Vector3.up*(2.06f-2.45f*age);
                if(j%3!=0)
                {
                    p.y=.43f+1.6f*age;
                    var point=new Color(1f,.88f,.47f,.52f*fade);
                    var side=Vector3.right*.022f;
                    WildFace(p-side,p+side,p+Vector3.up*.067f,point,point,point);
                    continue;
                }
                var axis=Heading17(seed+time*3.3f);
                var edge=new Vector3(-axis.z,.64f*Mathf.Sin(5*time+seed),axis.x)*.053f;
                var honey=new Color(.99f,.73f,.27f,.85f*fade);
                var olive=new Color(.34f,.51f,.21f,.82f*fade);
                WildFace(p-axis*.11f,p+edge,p+axis*.11f,olive,honey,honey);
                WildFace(p-axis*.11f,p-edge,p+axis*.11f,olive,olive,honey);
            }
        }

        private void SeeWildActor(uint tick,int seat,GameObject actor)
        {
            if((uint)seat>=wildSteps.Length || actor==null || !actor.activeInHierarchy ||
                actor==veiledSubject || !InShot(actor.transform.position))return;
            var p=actor.transform.position;
            wildSteps[seat].Observe(tick,p.x,p.z);
            wildSeen|=1<<seat;
        }

        private bool NearPool(float x,float z)
        {
            float dx=x-jadePools.x,dz=z-jadePools.y;
            float u=x-jadePools.z,v=z-jadePools.w;
            return Mathf.Min(dx*dx+dz*dz,u*u+v*v)<64;
        }

        // A final handful of chips rolls out of a fault and settles.
        // Consume only spare fauna triangles after wakes and combat cues.
        private void SettleShale(uint tick,float extra)
        {
            if(!hasHistory || CrowdedFight || ArtTier<2 || historyTick!=tick ||
                projectedQa!=null || sim==null || historyOwner!=sim)return;
            int spots=2;
            for(int i=0;i<history.Length && spots>0;i++)
            {
                var scar=history[i];
                if(scar.Kind!=LegendCycle.Engraving.Fissure || tick<scar.Tick)continue;
                float age=(tick-scar.Tick+extra)/MatchMotion.TickRate;
                if(age>2.65f)continue;
                var center=new Vector3(scar.X,0,scar.Z);
                if(!InShot(center) || sim.UsesTeamVision &&
                    !sim.CanSeePoint(sim.LocalTeam,new System.Numerics.Vector2(scar.X,scar.Z)))continue;
                --spots;
                var clay=new Color(.61f,.39f,.28f);
                var shale=new Color(.31f,.23f,.22f);
                var lip=new Color(.94f,.79f,.54f);
                for(int j=0;j<7 && wildPoints.Count+9<=wildLimit;j++)
                {
                    float t=age-.073f*j;
                    if(t<0)continue;
                    float roll=Mathf.Clamp01(t*1.37f);
                    float bounce=Mathf.Clamp01((t-.73f)*2.77f);
                    float h=1.1f*roll*(1-roll)+.34f*bounce*(1-bounce);
                    var d=Heading17(2.4f*j+scar.X);
                    float span=.064f*(1f-Mathf.SmoothStep(0f,1f,(age-1.6f)*.96f));
                    var at=center+d*(scar.Radius*(.17f+.47f*roll+.13f*bounce))+Vector3.up*(h-.012f);
                    var across=Vector3.Cross(d,Vector3.up)*span;
                    var front=at+d*(span*1.63f);
                    var peak=at+Vector3.up*span;
                    WildFace(at-across,at+across,peak,shale,clay,lip);
                    WildFace(at-across,peak,front,clay,lip,shale);
                    WildFace(front,peak,at+across,shale,lip,clay);
                }
            }
        }

        private void DrawWildlife()
        {
            int budget=WildTracks.TriangleBudget(fineLevels[6]==2?ArtTier:Mathf.Min(fineLevels[6],ArtTier));
            var frame=projectedQa!=null?projectedPlayback.Current:null;
            if(jadeFauna==null || battleCamera==null || academy!=null || budget==0 ||
                (projectedQa!=null ? frame==null || frame.Ended : sim==null || sim.Ended || proxies==null))
            {
                ForgetWildlife();
                return;
            }
            uint tick=frame!=null?frame.Tick:sim.TickIndex;
            int observer=frame!=null?frame.Seat:CameraSubjectIndex;
            int team=frame!=null?frame.Team:sim.LocalTeam;
            if((uint)observer>=wildSteps.Length){ForgetWildlife();return;}
            if(wildObserver!=observer || wildTeam!=team || wildPlayback!=(frame!=null))ForgetWildlife();
            wildObserver=observer;wildTeam=team;wildPlayback=frame!=null;
            wildPoints.Clear();wildOrder.Clear();wildMask.Clear();wildDyes.Clear();
            wildLimit=budget*3;
            wildSeen=0;
            if(frame!=null)
            {
                foreach(var e in frame.Entities)
                    if(e.Kind==MapEntityKind.Hero && e.Health>0 && (e.Flags&1)!=0 &&
                        projectedActors.TryGetValue((e.Kind,e.Id),out var root))
                        SeeWildActor(tick,e.Id,root);
            }
            else
                for(int i=0;i<proxies.Length && i<wildSteps.Length;i++)
                    if(sim.PlayerAt(i).Alive && sim.CanSeeHero(sim.LocalTeam,i))
                        SeeWildActor(tick,i,proxies[i]);
            for(int i=0;i<wildSteps.Length;i++)
                if((wildSeen&(1<<i))==0)wildSteps[i]=default;

            float extra=matchPaused || playbackPaused ? 0f : frame!=null ?
                Mathf.Clamp((Time.unscaledTime-projectedAt)*MatchMotion.TickRate,0f,3f) :
                Mathf.Clamp01((float)timeBank*MatchMotion.TickRate);
            float time=(tick+extra)/MatchMotion.TickRate;
            DrawAncients(tick,extra,time);
            // Underwater silhouettes must lie beneath the crests.
            if(ArtTier>=2 && !CrowdedFight)
            {
                Shoal(jadePools.x,jadePools.y,time,1);
                Shoal(jadePools.z,jadePools.w,time,-1);
            }
            Vector4 shock=Vector4.zero,wake=Vector4.zero;
            if(VisibleShock(out var at,out float force) && InShot(at))
            {
                float t=1-Mathf.Clamp01(force);
                shock=new Vector4(at.x,at.z,2.4f*t,1-t);
                if(NearPool(at.x,at.z))WaterBreak(at,t,1.43f,true);
            }
            var subject=wildSteps[observer];
            // Prioritise the subject's wake, then other visible heroes.
            for(int i=0;i<wildSteps.Length;i++)
            {
                var step=wildSteps[(observer+i)%wildSteps.Length];
                if(!step.Wake)continue;
                float t=Mathf.Clamp01((tick-step.Stamp+extra)/13f);
                float power=step.Dash?1.12f:.46f+.22f*step.Speed;
                if(i==0)wake=new Vector4(step.StartX,step.StartZ,t,power);
                if(!NearPool(step.StartX,step.StartZ))continue;
                WaterBreak(new Vector3(step.StartX,0,step.StartZ),t,power,step.Dash);
            }
            SettleShale(tick,extra);
            Shader.SetGlobalVector(WildShockId,shock);
            Shader.SetGlobalVector(WildWakeId,wake);
            if(lightGroves!=null && !CrowdedFight)
                for(int i=0;i<lightGroves.Length && i<wildPerches.Length;i++)
                {
                    var b=lightGroves[i];
                    var p=new Vector3(b.pos[0],.65f,b.pos[1]);
                    if(InShot(p))Copse(i,p,tick,extra,time,subject);
                    else wildPerches[i]=default;
                }
            if(wildPoints.Count==0)return;
            if(wildMesh==null)
            {
                wildMesh=new Mesh{name="Jade wildlife, wakes and drift"};
                wildMesh.MarkDynamic();
            }
            wildMesh.Clear();
            wildMesh.SetVertices(wildPoints);
            wildMesh.SetUVs(0,wildMask);
            wildMesh.SetColors(wildDyes);
            wildMesh.SetTriangles(wildOrder,0);
            Graphics.DrawMesh(wildMesh,Matrix4x4.identity,jadeFauna,0,battleCamera,0,null,
                ShadowCastingMode.Off,false,null,LightProbeUsage.Off);
        }
    }
}
