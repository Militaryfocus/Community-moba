using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Material footingMaterial;
        private Mesh footing;
        private readonly List<Vector3> footingVertices=new List<Vector3>(512);
        private readonly List<Vector3> footingUv=new List<Vector3>(512);
        private readonly List<Color32> footingColors=new List<Color32>(512);
        private readonly List<int> footingIndices=new List<int>(768);

        // Submit only presented actors. Do not query the simulation for an
        // unseen minion, or the offline roster during network playback.
        private void Stamp(Vector3 at,Vector3 forward,float width,float depth,Color32 tint,int layer)
        {
            var right=new Vector3(forward.z,0,-forward.x)*width;
            var up=new Vector3(forward.x,0,forward.z)*depth;
            at.y=layer>=3?-.042f:-.033f+.004f*layer;
            int k=footingVertices.Count;
            footingVertices.Add(at-right-up);
            footingVertices.Add(at-right+up);
            footingVertices.Add(at+right+up);
            footingVertices.Add(at+right-up);
            footingUv.Add(new Vector3(-1,-1,layer));
            footingUv.Add(new Vector3(-1,1,layer));
            footingUv.Add(new Vector3(1,1,layer));
            footingUv.Add(new Vector3(1,-1,layer));
            for(int i=0;i<4;i++)footingColors.Add(tint);
            footingIndices.Add(k);footingIndices.Add(k+1);footingIndices.Add(k+2);
            footingIndices.Add(k);footingIndices.Add(k+2);footingIndices.Add(k+3);
        }

        private void Footprint(GameObject actor,float radius,bool focus=false)
        {
            if(actor==null||!actor.activeInHierarchy||actor==veiledSubject)return;
            var at=actor.transform.position;
            var p=battleCamera.WorldToViewportPoint(at);
            if(p.z<=0 || p.x<-.14f || p.x>1.14f || p.y<-.22f || p.y>1.22f)return;
            // Keep the near lobe planted and stretch the softer penumbra
            // away from the actual sun. Lift is a presentation offset only.
            float lift=Mathf.Clamp01((at.y-.14f)*1.25f);
            float length=radius*(1.12f+.25f*lift);
            var centre=at+shadeAxis*(length*.24f);
            Stamp(centre,shadeAxis,radius*(.91f+.10f*lift),length,
                new Color32(8,21,37,(byte)(121-55*lift)),0);
            if(focus)Stamp(at,actor.transform.forward,radius*1.23f,radius*1.23f,new Color32(104,248,213,220),1);
        }

        private readonly LegendCycle.Scar[] history=new LegendCycle.Scar[20];
        private OfflineSkirmish historyOwner;
        private int historyTeam,historyObserver;
        private bool hasHistory;
        private uint historyTick;
        private void CheckHistory()
        {
            if(hasHistory && (historyOwner!=sim || projectedQa!=null || sim==null || ArtTier==0 ||
                historyTeam!=sim.LocalTeam || historyObserver!=CameraSubjectIndex ||
                historyTick>sim.TickIndex || sim.TickIndex-historyTick>MatchMotion.TickRate))
            {
                System.Array.Clear(history,0,history.Length);
                hasHistory=false;
            }
            historyOwner=sim;
            historyObserver=sim!=null?CameraSubjectIndex:-1;
            historyTeam=sim!=null?sim.LocalTeam:-1;
            historyTick=sim!=null?sim.TickIndex:0;
        }

        // Called only for a witnessed impact. The decal carries no entity,
        // target, skill range or authoritative zone duration.
        private void RememberSpellMark(Vector3 location,string clip,uint tick,float radius)
        {
            if(sim==null || projectedQa!=null || ArtTier==0 || tick>sim.TickIndex ||
                (sim.UsesTeamVision && !sim.CanSeePoint(sim.LocalTeam,
                    new System.Numerics.Vector2(location.x,location.z))))return;
            CheckHistory();
            var kind=LegendCycle.Trace(clip);
            if(kind==LegendCycle.Engraving.None)return;
            hasHistory=true;
            LegendCycle.Record(history,kind,location.x,location.z,radius,tick);
        }

        private void DrawHistory()
        {
            CheckHistory();
            if(!hasHistory || sim==null || projectedQa!=null || ArtTier==0)return;
            hasHistory=false;
            int budget=CrowdedFight?3:ArtTier==1?8:history.Length;
            for(int i=0;i<history.Length;i++)
            {
                var scar=history[i];
                if(scar.Kind==LegendCycle.Engraving.None)continue;
                float fade=scar.Fade(historyTick,MatchMotion.TickRate);
                if(scar.Tick>historyTick || (fade<=0 && historyTick>scar.Tick) ||
                    (sim.UsesTeamVision && !sim.CanSeePoint(historyTeam,
                        new System.Numerics.Vector2(scar.X,scar.Z))))
                {
                    history[i]=default;
                    continue;
                }
                hasHistory=true;
                var at=new Vector3(scar.X,0,scar.Z);
                if(fade<=0 || budget<=0 || !InShot(at))continue;
                // Continue checking the whole pool even when crowded, so
                // a discarded memory cannot reappear from behind the fog.
                float angle=scar.X*5.2f+scar.Z*3.1f;
                var forward=new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle));
                float age=(historyTick-scar.Tick)/(float)(MatchMotion.TickRate*scar.Duration);
                Stamp(at,forward,scar.Radius,scar.Radius*.86f,
                    new Color32((byte)(255*(1-age)),0,0,(byte)(fade*184)),(int)scar.Kind);
                budget--;
            }
        }

        private void DrawFooting()
        {
            if(footingMaterial==null || battleCamera==null || academy!=null)return;
            footingVertices.Clear();footingUv.Clear();footingColors.Clear();footingIndices.Clear();
            DrawHistory();
            DrawJadeRubble();
            if(projectedQa!=null)
            {
                var frame=projectedPlayback.Current;
                if(frame==null)return;
                foreach(var e in frame.Entities)
                {
                    if(e.Health<=0 || !projectedActors.TryGetValue((e.Kind,e.Id),out var root))continue;
                    if(e.Kind==MapEntityKind.Hero)Footprint(root,.83f,e.Id==frame.Seat);
                    else if(e.Kind==MapEntityKind.Minion)
                        Footprint(root,e.Variant==(int)LaneCombat.CreepKind.Lord?1.27f:.54f);
                    else if(e.Kind==MapEntityKind.Camp || e.Kind==MapEntityKind.Turtle)
                        Footprint(root,e.Kind==MapEntityKind.Turtle?.68f:.55f);
                }
            }
            else
            {
                if(sim==null || proxies==null)return;
                for(int i=0;i<proxies.Length;i++)
                {
                    if(!sim.PlayerAt(i).Alive || !sim.CanSeeHero(sim.LocalTeam,i))continue;
                    Footprint(proxies[i],.83f,i==CameraSubjectIndex);
                }
                foreach(var entry in creepActors)
                    if(visibleCreepIds.Contains(entry.Key))
                        Footprint(entry.Value.Root,entry.Value.Lord?1.27f:.54f);
                if(sim.Guardian!=null && sim.Guardian.Alive && sim.CanSeeGuardian(sim.LocalTeam))
                    Footprint(guardianModel,1.58f);

                // Only active renderers, including a witnessed fall until
                // the body disappears. Hidden camps never leave footprints.
                if(neutralView!=null)
                {
                    for(int i=0;i<neutralView.MemberCount;i++)Footprint(neutralView.MemberAt(i),.55f);
                    Footprint(neutralView.Turtle,.68f);
                }
            }
            if(footingIndices.Count==0)return;
            if(footing==null)
            {
                footing=new Mesh {name="Jade contact shadows"};
                footing.MarkDynamic();
            }
            footing.Clear();
            footing.SetVertices(footingVertices);
            footing.SetColors(footingColors);
            footing.SetUVs(0,footingUv);
            footing.SetTriangles(footingIndices,0,true);
            Graphics.DrawMesh(footing,Matrix4x4.identity,footingMaterial,0,battleCamera,0,null,
                ShadowCastingMode.Off,false,null,LightProbeUsage.Off);
        }
    }
}
