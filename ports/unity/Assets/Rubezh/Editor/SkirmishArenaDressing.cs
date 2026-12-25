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

        private static void CreateExteriorStrongholds(GameObject root,SkirmishView.Map map,Dictionary<string,Mesh> meshCache,Material material)
        {
            for(int team=0;team<2;team++)
            {
                float sign=team==0?-1:1;
                string key=team==0?"bastion_blue":"bastion_red";
                float x=map.half_width+2.45f,z=map.half_length+2.45f;
                const float radius=1.9f;
                if(x-radius<=map.half_width||z-radius<=map.half_length)
                    throw new BuildFailedException("Exterior bastion touches gameplay bounds");
                var corner=ArchitectureProp(root,"Exterior stronghold-"+team,sign*x,sign*z,radius,1f,key,team,meshCache,material);
                var posCorner=corner.transform.position;
                posCorner.y=GroundElevation(posCorner.x,posCorner.z,map)+.02f;
                corner.transform.position=posCorner;
                corner.transform.rotation=Quaternion.Euler(0,team==0?45:225,0);
                var west=ArchitectureProp(root,"Flanking exterior gate A-"+team,sign*x,sign*(z-5.0f),radius,.72f,key,team,meshCache,material);
                var posWest=west.transform.position;
                posWest.y=GroundElevation(posWest.x,posWest.z,map)+.02f;
                west.transform.position=posWest;
                west.transform.rotation=Quaternion.Euler(0,team==0?90:270,0);
                var east=ArchitectureProp(root,"Flanking exterior gate B-"+team,sign*(x-5.0f),sign*z,radius,.72f,key,team,meshCache,material);
                var posEast=east.transform.position;
                posEast.y=GroundElevation(posEast.x,posEast.z,map)+.02f;
                east.transform.position=posEast;
                east.transform.rotation=Quaternion.Euler(0,team==0?0:180,0);
            }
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
        // Sparse ankle-high 3D leaves are scenery, not extra hiding
        // places. Exclude every route, camp, objective, brush and collider
        // before generating any vertex. Batch four independent cells.
        private static void CreateLowForestFloor(GameObject root,SkirmishView.Map map,Material paint)
        {
            var material=NewMapMaterial(paint,"Arena-low-floor",null,.022f,.28f,0,.06f);
            material.SetFloat("_StoneDetail",0);material.enableInstancing=false;EditorUtility.SetDirty(material);
            var cells=new[]{new LandscapeMesh(),new LandscapeMesh(),new LandscapeMesh(),new LandscapeMesh()};
            var rng=new System.Random(27192);
            int planted=0;
            var turtle=ReadSpiritArtSites();
            var trails=JsonUtility.FromJson<ThreeTrails>(Require<TextAsset>(Imported+"ports/unity/Art/Map/arena_three_minimap.json").text);
            for(int attempt=0;attempt<4000&&planted<360;attempt++)
            {
                float x=(Unit(rng)*2-1)*(map.half_width-1),z=(Unit(rng)*2-1)*(map.half_length-1);
                var p=new N2(x,z);bool reject=false;
                foreach(var lane in map.routes)if(lane.DistanceTo(p)<lane.width*.5f+.65f){reject=true;break;}
                if(reject||N2.Distance(p,map.Core(0))<5.4f||N2.Distance(p,map.Core(1))<5.4f)continue;
                foreach(var trail in trails.trails)
                {
                    for(int i=1;i<trail.points.Length;i++)
                    {
                        var a=P(trail.points[i-1]);var b=P(trail.points[i]);var d=b-a;
                        float t=d.sqrMagnitude>0?Mathf.Clamp01(Vector2.Dot(new Vector2(x,z)-a,d)/d.sqrMagnitude):0;
                        if(Vector2.Distance(new Vector2(x,z),a+d*t)<trail.width*.5f+.28f){reject=true;break;}
                    }
                    if(reject)break;
                }
                if(reject)continue;
                foreach(var o in map.obstacles)if(N2.Distance(p,new N2(o.pos[0],o.pos[1]))<o.radius+.25f){reject=true;break;}
                if(reject)continue;
                foreach(var o in map.towers)if(N2.Distance(p,new N2(o.pos[0],o.pos[1]))<o.radius+.45f){reject=true;break;}
                if(reject)continue;
                foreach(var b in map.brushes)
                {
                    float rx=b.radii[0]+.28f,rz=b.radii[1]+.28f,dx=(x-b.pos[0])/rx,dz=(z-b.pos[1])/rz;
                    if(dx*dx+dz*dz<1){reject=true;break;}
                }
                if(reject)continue;
                foreach(var c in map.side_camps.sites)if(N2.Distance(p,new N2(c.center[0],c.center[1]))<3.25f){reject=true;break;}
                if(reject||N2.Distance(p,new N2(map.strazh.pos[0],map.strazh.pos[1]))<6.45f)continue;
                foreach(var site in turtle)if(N2.Distance(p,new N2(site.x,site.y))<3.4f){reject=true;break;}
                if(reject)continue;
                var m=cells[(x<0?0:1)+(z<0?0:2)];
                var ground=new Vector3(x,-.10f,z);
                Color dark=new Color(.18f,.31f,.16f),light=new Color(.35f,.48f,.23f);
                for(int j=0;j<3;j++)
                    Leaf(m,ground,Unit(rng)*Mathf.PI*2,.09f+Unit(rng)*.13f,.017f,.065f+Unit(rng)*.105f,dark,light);
                planted++;
            }
            for(int i=0;i<cells.Length;i++)if(cells[i].Points.Count>0)PersistLandscapeCell(root,"Arena-floor-leaves-"+i,cells[i],material,false);
            Debug.Log($"ARENA_LOW_FLOOR {planted} sparse non-concealment tufts");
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
