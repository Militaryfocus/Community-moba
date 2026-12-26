using System;
using System.Collections.Generic;
using Rubezh.Preview;
using Rubezh.Simulation;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using N2=System.Numerics.Vector2;

namespace Rubezh.EditorTools
{
    // Decorative detail follows the immutable gameplay geometry. All
    // combat-surface additions are flat/inlays; tall fortress props are
    // outside the playable rectangle and have no Collider.
    public static partial class SkirmishApk
    {
        [Serializable] private sealed class SpiritArtLayout { public ArenaRoute.Point[] river_sites; }
        private static Vector2[] ReadSpiritArtSites()
        {
            var spec=JsonUtility.FromJson<SpiritArtLayout>(Require<TextAsset>(Imported+"ports/unity/Art/Map/arena_three_neutrals.json").text);
            if(spec==null||spec.river_sites?.Length!=2)throw new BuildFailedException("Missing authored Turtle sites");
            return new[]{P(spec.river_sites[0]),P(spec.river_sites[1])};
        }

        private static void ArcInlay(LandscapeMesh m,Vector3 c,float inner,float outer,float from,float to,int segments,Color color)
        {
            for(int i=0;i<segments;i++)
            {
                float a=Mathf.Lerp(from,to,i/(float)segments),b=Mathf.Lerp(from,to,(i+1)/(float)segments);
                m.Quad(Polar(c,inner,a,0),Polar(c,inner,b,0),Polar(c,outer,b,0),Polar(c,outer,a,0),color,color);
            }
        }
        private static void DiamondInlay(LandscapeMesh m,Vector3 c,float size,float angle,Color color)
        {
            GroundTriangle(m,Polar(c,size,angle,0),Polar(c,size*.52f,angle+Mathf.PI*.5f,0),Polar(c,size,angle+Mathf.PI,0),color);
            GroundTriangle(m,Polar(c,size,angle,0),Polar(c,size,angle+Mathf.PI,0),Polar(c,size*.52f,angle-Mathf.PI*.5f,0),color);
        }
        private static void FlatStrip(LandscapeMesh m,Vector2 a,Vector2 b,float width,float height,Color color)
        {
            var d=b-a;if(d.sqrMagnitude<.00001f)return;
            var n=Perpendicular(d.normalized)*width*.5f;
            m.Quad(OnGround(a+n,height),OnGround(b+n,height),OnGround(b-n,height),OnGround(a-n,height),color,color);
        }
        private static Color CampTone(string reward)=>reward switch
        {
            "purple"=>new Color(.55f,.29f,.80f),"orange"=>new Color(.91f,.51f,.18f),
            "special"=>new Color(.28f,.72f,.60f),_=>new Color(.58f,.66f,.34f)
        };
        // Original CC0 ferns and grass on the existing photo atlas. Low decorative
        // growth must never be confused with the tall tactical concealment bushes.
        // Placement is deterministic and validated in world space before batching.
        private static void CreateLowForestFloor(GameObject root,SkirmishView.Map map)
        {
            const string folder=Imported+"ports/unity/Art/Map/Foliage/";
            var shader=Require<Shader>("Assets/Rubezh/Art/UnderstoryFoliage.shader");
            var materialPath=Generated+"/NaturalForestFloor.mat";
            var material=AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if(material==null){material=new Material(shader);AssetDatabase.CreateAsset(material,materialPath);}else material.shader=shader;
            material.SetTexture("_MainTex",RequirePbrTexture(folder+"understory_albedo.png",false,true,1024,true));
            material.SetTexture("_NormalMap",RequirePbrTexture(folder+"understory_normal.png",true,false));
            material.SetTexture("_ORM",RequirePbrTexture(folder+"understory_orm.png",false,false));
            material.SetColor("_Tint",new Color(1.02f,1.08f,.96f,1));
            material.SetFloat("_Cull",0f);material.SetFloat("_Cutoff",.44f);
            material.SetFloat("_Wind",.012f);material.SetFloat("_CoverReveal",1f);
            material.enableInstancing=false;EditorUtility.SetDirty(material);
            string[] names={"arena_floor_fern_a","arena_floor_fern_b","arena_floor_grass_a","arena_floor_grass_b"};
            var prototypes=new (Mesh mesh,Matrix4x4 local)[names.Length];
            for(int i=0;i<names.Length;i++)
            {
                string path=folder+names[i]+".glb";
                if(AssetDatabase.LoadAssetAtPath<GameObject>(path)==null)AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                var prefab=Require<GameObject>(path);var filters=prefab.GetComponentsInChildren<MeshFilter>(true);
                if(filters.Length!=1||filters[0].sharedMesh==null)throw new BuildFailedException("Invalid floor plant "+names[i]);
                var f=filters[0];var local=prefab.transform.worldToLocalMatrix*f.transform.localToWorldMatrix;
                var mesh=f.sharedMesh;
                if(mesh.subMeshCount!=1||mesh.GetIndexCount(0)/3>360)throw new BuildFailedException("Forest floor triangle budget exceeded");
                foreach(var v in mesh.vertices)
                {
                    var a=local.MultiplyPoint3x4(v);
                    if(new Vector2(a.x,a.z).magnitude>1.003f||a.y<-.003f||a.y>1.003f)
                        throw new BuildFailedException("Forest floor source lost normalization");
                }
                prototypes[i]=(mesh,local);
            }
            var turtle=ReadSpiritArtSites();
            var trails=JsonUtility.FromJson<ThreeTrails>(Require<TextAsset>(Imported+"ports/unity/Art/Map/arena_three_minimap.json").text);
            bool Free(float x,float z,float pad)
            {
                if(Mathf.Abs(x)+pad>map.half_width-.5f||Mathf.Abs(z)+pad>map.half_length-.5f)return false;
                var p=new N2(x,z);
                foreach(var lane in map.routes)if(lane.DistanceTo(p)<lane.width*.5f+.28f+pad)return false;
                if(N2.Distance(p,map.Core(0))<5.4f+pad||N2.Distance(p,map.Core(1))<5.4f+pad)return false;
                var at=new Vector2(x,z);
                foreach(var trail in trails.trails)for(int i=1;i<trail.points.Length;i++)
                {
                    var a=P(trail.points[i-1]);var b=P(trail.points[i]);var d=b-a;
                    float t=d.sqrMagnitude>0?Mathf.Clamp01(Vector2.Dot(at-a,d)/d.sqrMagnitude):0;
                    if(Vector2.Distance(at,a+d*t)<trail.width*.5f+.13f+pad)return false;
                }
                foreach(var o in map.obstacles)if(N2.Distance(p,new N2(o.pos[0],o.pos[1]))<o.radius+.10f+pad)return false;
                foreach(var o in map.towers)if(N2.Distance(p,new N2(o.pos[0],o.pos[1]))<o.radius+.30f+pad)return false;
                foreach(var o in map.stones)if(N2.Distance(p,new N2(o.pos[0],o.pos[1]))<o.radius+.18f+pad)return false;
                foreach(var b in map.brushes)
                {
                    // Scaling by the smaller ellipse radius conservatively
                    // contains the Minkowski expansion of the hiding zone.
                    float k=1+(pad+.14f)/Mathf.Min(b.radii[0],b.radii[1]);
                    float dx=(x-b.pos[0])/(k*b.radii[0]),dz=(z-b.pos[1])/(k*b.radii[1]);
                    if(dx*dx+dz*dz<1)return false;
                }
                foreach(var c in map.side_camps.sites)if(N2.Distance(p,new N2(c.center[0],c.center[1]))<3.25f+pad)return false;
                if(N2.Distance(p,new N2(map.strazh.pos[0],map.strazh.pos[1]))<6.45f+pad)return false;
                foreach(var site in turtle)if(Vector2.Distance(at,site)<3.4f+pad)return false;
                return true;
            }
            const int MaxPlants=176,Grid=4;
            var cells=new List<CombineInstance>[Grid*Grid];for(int i=0;i<cells.Length;i++)cells[i]=new List<CombineInstance>();
            var centers=new List<Vector2>();var rng=new System.Random(27192);int fernCount=0;uint totalTriangles=0;
            for(int attempt=0;attempt<9000&&centers.Count<MaxPlants;attempt++)
            {
                float angle=Unit(rng)*Mathf.PI*2f,dx=Mathf.Cos(angle),dz=Mathf.Sin(angle),x,z;
                bool patch=attempt%5!=4;
                if(patch)
                {
                    // Small natural colonies favour island and brush outskirts,
                    // not uniform random black flecks across the battlefield.
                    int anchor=rng.Next(map.obstacles.Length+map.brushes.Length);
                    float offset=.64f+Unit(rng)*1.46f;
                    if(anchor<map.obstacles.Length)
                    {
                        var o=map.obstacles[anchor];x=o.pos[0]+dx*(o.radius+offset);z=o.pos[1]+dz*(o.radius+offset);
                    }
                    else
                    {
                        var b=map.brushes[anchor-map.obstacles.Length];
                        x=b.pos[0]+dx*(b.radii[0]+offset);z=b.pos[1]+dz*(b.radii[1]+offset);
                    }
                }
                else
                {
                    x=(Unit(rng)*2-1)*(map.half_width-1);z=(Unit(rng)*2-1)*(map.half_length-1);
                }
                bool fern=Unit(rng)<.76f;int kind=fern?rng.Next(2):2+rng.Next(2);
                float radius=fern?.32f+.10f*Unit(rng):.25f+.06f*Unit(rng);
                float height=fern?.20f+.07f*Unit(rng):.16f+.065f*Unit(rng);
                // The source is normalized to radius 1/height 1. The margin
                // includes a conservative .025m allowance for visual wind.
                if(!Free(x,z,radius+.025f))continue;
                var center=new Vector2(x,z);bool overlapping=false;
                foreach(var old in centers)if(Vector2.SqrMagnitude(old-center)<.61f*.61f){overlapping=true;break;}
                if(overlapping)continue;
                int ix=Mathf.Clamp((int)((x+map.half_width)/(2*map.half_width)*Grid),0,Grid-1);
                int iz=Mathf.Clamp((int)((z+map.half_length)/(2*map.half_length)*Grid),0,Grid-1);
                var src=prototypes[kind];var transform=Matrix4x4.TRS(new Vector3(x,-.10f,z),Quaternion.Euler(0,angle*Mathf.Rad2Deg,0),new Vector3(radius,height,radius))*src.local;
                // Actual transformed vertices, not only placement centers.
                bool legal=true;
                foreach(var v in src.mesh.vertices)
                {
                    var q=transform.MultiplyPoint3x4(v);
                    if(q.y<-.11f||q.y>.18f||!Free(q.x,q.z,.025f)){legal=false;break;}
                }
                if(!legal)continue;
                cells[ix+iz*Grid].Add(new CombineInstance{mesh=src.mesh,transform=transform});
                centers.Add(center);totalTriangles+=src.mesh.GetIndexCount(0)/3;if(fern)fernCount++;
            }
            if(centers.Count<100||totalTriangles>63500)throw new BuildFailedException("Forest floor arrangement/budget mismatch");
            int batches=0;
            for(int i=0;i<cells.Length;i++)if(cells[i].Count>0)
            {
                // Reuse the existing validated one-material mesh batching path.
                // No collider, visibility volume or shadow caster is created.
                NaturalRockBatch(root,"Forest floor cell-"+i,cells[i],material,false,p=>p.y>=-.11f&&p.y<=.18f&&Free(p.x,p.z,.025f));
                batches++;
            }
            Debug.Log($"NATURAL_LOW_FLOOR_OK: {centers.Count} low plants ({fernCount} ferns), {totalTriangles} triangles, {batches} spatial batches, shared atlas, no concealment or shadows");
        }
        private static void CreateArenaInlays(GameObject root,SkirmishView.Map map,Material paint)
        {
            var inlay=NewMapMaterial(paint,"Arena-inlays",null,0,1,0,.24f);
            inlay.SetFloat("_StoneDetail",.14f);inlay.SetFloat("_Glow",.045f);inlay.enableInstancing=false;EditorUtility.SetDirty(inlay);
            var teamMesh=new LandscapeMesh();
            var gold=new Color(.64f,.48f,.27f);
            for(int team=0;team<2;team++)
            {
                N2 at=map.Core(team);var c=new Vector3(at.X,.025f,at.Y);
                var tint=team==0?new Color(.30f,.62f,.82f):new Color(.81f,.36f,.25f);
                // Engraved base plaza: two segmented stone courses and
                // six compass petals, all millimetre-flat, never obstacles.
                var mosaic=new Vector3(c.x,.014f,c.z);
                for(int i=0;i<24;i++)
                {
                    float a=i*Mathf.PI/12;
                    Color tile=i%2==0?new Color(.34f,.39f,.39f):new Color(.41f,.46f,.44f);
                    ArcInlay(teamMesh,mosaic,3.98f,4.38f,a+.013f,a+.249f,3,tile);
                    ArcInlay(teamMesh,mosaic,2.50f,2.83f,a+.016f,a+.247f,3,Color.Lerp(tile,tint,.20f));
                }
                for(int i=0;i<6;i++)
                {
                    float a=i*Mathf.PI/3;
                    DiamondInlay(teamMesh,Polar(c,3.0f,a,.004f),.49f,a,Color.Lerp(gold,tint,.45f));
                    ArcInlay(teamMesh,c,2.96f,3.02f,a+.22f,a+.78f,5,gold);
                }
                // Open compass band on the actual fountain radius; does not
                // introduce a wall, elevation or collision assumption.
                ArcInlay(teamMesh,c,map.fountain_radius-.09f,map.fountain_radius+.025f,0,Mathf.PI*2,64,tint);
                ArcInlay(teamMesh,c,2.1f,2.22f,0,Mathf.PI*2,48,gold);
                for(int i=0;i<12;i++)
                {
                    float a=i*Mathf.PI/6;
                    ArcInlay(teamMesh,c,3.7f,3.83f,a+.08f,a+.43f,3,gold);
                    DiamondInlay(teamMesh,Polar(c,3.4f,a,0),.24f,a,tint);
                }
                // Visible lane gates are only flat threshold stones, aligned
                // to the three existing routes and their exits from base.
                foreach(var route in map.routes)
                {
                    var p=route.TeamAt(team,4.0f);var next=route.TeamAt(team,5.0f);
                    var d=new Vector2(next.X-p.X,next.Y-p.Y).normalized;
                    var point=new Vector2(p.X,p.Y);
                    var n=Perpendicular(d)*1.25f;
                    FlatStrip(teamMesh,point-n,point+n,.22f,.026f,tint);
                    FlatStrip(teamMesh,point-n+d*.34f,point+n+d*.34f,.06f,.024f,gold);
                }
            }
            GroundCell(root,"Faction court seals",teamMesh,inlay);

            var camps=new LandscapeMesh();
            for(int i=0;i<map.side_camps.sites.Length;i++)
            {
                var site=map.side_camps.sites[i];
                var c=new Vector3(site.center[0],-.011f,site.center[1]);
                var tint=CampTone(site.reward);bool buff=site.reward=="purple"||site.reward=="orange";
                float r=buff?2.68f:1.68f;
                for(int j=0;j<8;j++)
                {
                    float a=j*Mathf.PI/4;
                    ArcInlay(camps,c,r-.16f,r,a+.08f,a+.65f,4,tint);
                    DiamondInlay(camps,Polar(c,r-.35f,a+.365f,.002f),.12f,a,gold);
                }
            }
            GroundCell(root,"Typed jungle site seals",camps,inlay);
            var objective=new LandscapeMesh();
            var bluegreen=new Color(.25f,.63f,.62f);
            var sites=ReadSpiritArtSites();
            foreach(var site in sites)
            {
                var c=new Vector3(site.x,.001f,site.y);
                ArcInlay(objective,c,1.02f,1.11f,0,Mathf.PI*2,30,bluegreen);
                for(int i=0;i<8;i++)
                    DiamondInlay(objective,Polar(c,1.3f,i*Mathf.PI/4,.003f),.10f,i*Mathf.PI/4,gold);
            }
            var boss=new Vector3(map.strazh.pos[0],.001f,map.strazh.pos[1]);
            for(int i=0;i<12;i++)
                ArcInlay(objective,boss,3.87f,3.99f,i*Mathf.PI/6+.04f,i*Mathf.PI/6+.40f,4,gold);
            GroundCell(root,"Objective court markings",objective,inlay);

            // Broken stone edge and herringbone joints continue to follow
            // the authored lane polyline. Avoid the fountain disks.
            var laneMesh=new LandscapeMesh();
            var edge=new Color(.56f,.54f,.43f);var seam=new Color(.45f,.45f,.37f);
            foreach(var route in map.routes)
            {
                float reach=route.width*.5f-.20f;
                for(float s=5.0f;s<route.Length-5.2f;s+=1.3f)
                {
                    var u=route.At(s);var v=route.At(s+1.3f);
                    Vector2 a=new Vector2(u.X,u.Y),b=new Vector2(v.X,v.Y);
                    var d=(b-a).normalized;var n=Perpendicular(d);
                    // short independent edge bands, no continuous wall
                    FlatStrip(laneMesh,a+n*reach,b+n*reach,.12f,-.029f,edge);
                    FlatStrip(laneMesh,a-n*reach,b-n*reach,.12f,-.029f,edge);
                    var mid=(a+b)*.5f;
                    FlatStrip(laneMesh,mid-n*(reach-.21f),mid+n*(reach-.21f),.028f,-.030f,seam);
                }
            }
            GroundCell(root,"Three-lane masonry seams",laneMesh,inlay);
        }
    }
}
