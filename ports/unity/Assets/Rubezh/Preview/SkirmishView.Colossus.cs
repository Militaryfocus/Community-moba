using System.Collections.Generic;
using UnityEngine;
using Rubezh.Simulation;
using Attack=Rubezh.Simulation.OfflineSkirmish.StoneAttack;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private CairnActor cairn;
        private sealed class CairnActor
        {
            // Assemble whole rigid segments, not a renderer per jewel. The plates
            // detach independently while the underlying stone remains intact.
            private sealed class Carver
            {
                private readonly List<Vector3> corners=new List<Vector3>();
                private readonly List<Color> paint=new List<Color>();
                private readonly List<int> indices=new List<int>();
                private readonly List<Vector2> uv=new List<Vector2>();
                private void Face(Vector3 a,Vector3 b,Vector3 c,Color ink)
                {
                    int start=corners.Count;
                    corners.Add(a);corners.Add(b);corners.Add(c);
                    for(int i=0;i<3;i++){paint.Add(ink);indices.Add(start+i);}
                    uv.Add(Vector2.zero);uv.Add(Vector2.up);uv.Add(Vector2.right);
                }
                internal void Stone(float x,float y,float z,float w,float h,float d,Color dye,
                    float lean=0,float taper=.46f,int sides=6)
                {
                    var q=Quaternion.Euler(0,0,lean);
                    var center=new Vector3(x,y,z);
                    Vector3 P(int j,int r)
                    {
                        float angle=(j+.5f)*2*Mathf.PI/sides;
                        float t=r==0?.58f:r==1?1:taper;
                        return center+q*new Vector3(Mathf.Sin(angle)*w*t,h*(r==0?-.5f:r==1?-.06f:.5f),Mathf.Cos(angle)*d*t);
                    }
                    for(int j=0;j<sides;j++)
                    {
                        var ink=dye*Mathf.Lerp(.77f,1.1f,(j*7%5)*.25f);ink.a=1;
                        for(int r=0;r<2;r++)
                        {
                            var shade=Color.Lerp(ink,new Color(.01f,.02f,.06f),r==0?.27f:0);
                            Face(P(j,r),P(j+1,r),P(j,r+1),shade);
                            Face(P(j+1,r),P(j+1,r+1),P(j,r+1),shade);
                        }
                        Face(center+q*Vector3.up*(h*.5f),P(j,2),P(j+1,2),dye);
                        Face(center-q*Vector3.up*(h*.5f),P(j+1,0),P(j,0),ink);
                    }
                }
                internal Mesh Finish(string name)
                {
                    var mesh=new Mesh{name=name};
                    mesh.SetVertices(corners);mesh.SetColors(paint);mesh.SetUVs(0,uv);
                    mesh.SetTriangles(indices,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
                    corners.Clear();paint.Clear();indices.Clear();uv.Clear();
                    return mesh;
                }
            }
            internal readonly GameObject Root;
            private readonly Transform chest,crown,gem;
            private readonly Transform[] arms=new Transform[2],feet=new Transform[2],mantle=new Transform[2];
            private readonly List<Mesh> pieces=new List<Mesh>();
            private float breakAt=-1;
            internal CairnActor(Transform level,Material mineral)
            {
                Root=new GameObject("Jade Colossus");
                Root.transform.SetParent(level,false);
                var carve=new Carver();
                var rock=new Color(.14f,.22f,.28f);
                var jade=new Color(.056f,.54f,.48f);
                var fire=new Color(.55f,1,.85f);
                var gold=new Color(1f,.72f,.24f);
                Transform Segment(string name,Transform parent,float x,float y,float z)
                {
                    var child=new GameObject(name);
                    var tr=child.transform;
                    tr.SetParent(parent,false);tr.localPosition=new Vector3(x,y,z);
                    var mesh=carve.Finish(name);
                    pieces.Add(mesh);
                    child.AddComponent<MeshFilter>().sharedMesh=mesh;
                    child.AddComponent<MeshRenderer>().sharedMaterial=mineral;
                    return tr;
                }
                carve.Stone(0,-.55f,0,.49f,.65f,.4f,jade);
                carve.Stone(0,-.4f,0,.53f,.21f,.45f,gold);
                carve.Stone(0,.15f,0,.87f,1.08f,.52f,rock,0,.80f,8);
                for(int s=-1;s<=1;s+=2)
                {
                    for(int j=0;j<3;j++)
                        carve.Stone(s*(.29f+j*.094f),-.22f+j*.24f,.37f,.16f,.56f,.17f,jade,-s*56);
                    carve.Stone(s*.31f,.53f,.37f,.099f,.68f,.12f,gold,-s*62);
                    carve.Stone(s*.32f,.92f,-.41f,.18f,1.72f,.22f,jade,-s*17,.03f);
                }
                chest=Segment("Gate",Root.transform,0,1.64f,0);
                carve.Stone(0,0,0,.24f,.65f,.19f,fire,0,.06f,5);
                gem=Segment("Jade heart",chest,0,.19f,.52f);
                carve.Stone(0,0,0,.38f,.76f,.38f,rock,0,.86f,7);
                carve.Stone(0,.09f,.33f,.075f,.38f,.085f,fire);
                carve.Stone(0,.42f,0,.40f,.18f,.39f,gold);
                for(int s=-1;s<=1;s+=2)
                {
                    carve.Stone(s*.32f,.46f,0,.125f,.76f,.15f,gold,-s*24,.04f);
                    carve.Stone(s*.15f,.14f,.29f,.057f,.31f,.09f,fire,-s*73);
                    carve.Stone(s*.25f,-.106f,.18f,.13f,.46f,.14f,jade,-s*22);
                }
                crown=Segment("Mask",chest,0,.92f,.1f);
                for(int j=0;j<2;j++)
                {
                    int s=j*2-1;
                    carve.Stone(0,.52f,-.07f,.34f,.92f,.33f,rock,s*9);
                    carve.Stone(0,.38f,0,.36f,.56f,.37f,jade);
                    carve.Stone(0,.19f,.13f,.36f,.32f,.48f,rock);
                    carve.Stone(0,.25f,.40f,.26f,.11f,.16f,gold);
                    feet[j]=Segment("Strider",Root.transform,s*.42f,0,0);
                    carve.Stone(s*.18f,.035f,0,.405f,.79f,.39f,rock);
                    carve.Stone(s*.24f,-.45f,.13f,.24f,.39f,.27f,fire);
                    carve.Stone(s*.21f,-.73f,.23f,.405f,.91f,.405f,jade);
                    carve.Stone(s*.21f,-.8f,.23f,.424f,.18f,.435f,gold);
                    for(int f=-1;f<=1;f++)carve.Stone(s*.19f+.18f*f,-1.13f,.35f,.131f,.51f,.25f,rock,0,.79f);
                    arms[j]=Segment("Breaker",chest,s*.82f,.23f,0);
                    carve.Stone(s*.16f,.16f,0,.56f,.61f,.48f,gold);
                    carve.Stone(s*.16f,.32f,0,.56f,.68f,.51f,jade,-s*22);
                    for(int p=0;p<3;p++)carve.Stone(s*(.05f+p*.19f),.59f-p*.111f,0,.15f,1.02f,.16f,
                        p==0?fire:gold,-s*(18+p*21),.05f);
                    mantle[j]=Segment("Seal",arms[j],0,0,0);
                }
            }
            internal void Pose(Transform actor,OfflineSkirmish.Course c,uint tick)
            {
                Root.transform.SetPositionAndRotation(actor.position,actor.rotation);
                float t=tick/(float)MatchMotion.TickRate;
                float stride=Mathf.Sin(t*(c.Phase==3?8f:4f));
                bool wind=c.Warning!=Attack.Rest;
                float lift=wind?Mathf.SmoothStep(0,1,(tick-c.WarningAt)/(float)(c.StrikeAt-c.WarningAt)):0;
                float slam=c.LastImpact==0?0:Mathf.Clamp01(1-(tick-c.LastImpact)/12f);
                if(c.Phase==3&&breakAt<0)breakAt=t;
                float shatter=breakAt<0?0:Mathf.Clamp01((t-breakAt)*1.6f);
                chest.localPosition=new Vector3(0,1.64f+stride*.03f+.16f*lift-.31f*slam,0);
                chest.localRotation=Quaternion.Euler(26*slam-17*lift,c.Warning==Attack.Sweep?62*lift:stride*6,0);
                crown.localRotation=Quaternion.Euler(12*lift-22*slam,0,0);
                gem.localScale=Vector3.one*(1+lift*.4f+.1f*Mathf.Sin(6*t));
                gem.localRotation=Quaternion.Euler(0,t*80,0);
                for(int j=0;j<2;j++)
                {
                    int side=j*2-1;
                    feet[j].localPosition=new Vector3(.42f*side,.02f+Mathf.Max(0,side*stride)*.086f,side*Mathf.Cos(t*4)*.1f);
                    arms[j].localRotation=Quaternion.Euler(17+stride*side*9+(c.Warning==Attack.Cleave&&j==0?30:121)*lift-16*slam,0,side*(15+lift*22));
                    if(shatter>0)
                    {
                        mantle[j].localPosition=new Vector3(side*shatter,shatter*(1-2.8f*shatter),-.35f*shatter);
                        mantle[j].localRotation=Quaternion.Euler(0,0,side*shatter*128);
                        if(shatter>=1&&mantle[j].gameObject.activeSelf)mantle[j].gameObject.SetActive(false);
                    }
                }
            }
            internal void Release()
            {
                foreach(var m in pieces)Object.Destroy(m);
                if(Root!=null)Object.Destroy(Root);
            }
        }
        private void ReleaseColossus(){cairn?.Release();cairn=null;}
        private void PresentColossus()
        {
            var c=sim?.Expedition;
            if(c==null||!c.Giant||fineryMaterial==null)return;
            var seat=proxies[c.Rival];
            bool visible=seat.activeSelf&&sim.PlayerAt(c.Rival).Alive&&sim.CanSeeHero(sim.LocalTeam,c.Rival);
            if(visible && cairn==null)
            {
                cairn=new CairnActor(transform,fineryMaterial);
                foreach(var part in seat.GetComponentsInChildren<Renderer>(true))part.enabled=false;
            }
            if(cairn==null)return;
            if(cairn.Root.activeSelf!=visible)cairn.Root.SetActive(visible);
            if(visible)cairn.Pose(seat.transform,c,sim.TickIndex);
        }
    }
}
