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
            at.y=-.033f+.004f*layer;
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

        private void DrawFooting()
        {
            if(footingMaterial==null || battleCamera==null || academy!=null)return;
            footingVertices.Clear();footingUv.Clear();footingColors.Clear();footingIndices.Clear();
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
