using System;
using System.Collections.Generic;
using Rubezh.Preview;
using Rubezh.Simulation;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    // All the artwork below is generated from the same immutable battle layout
    // consumed by the simulation. The old Godot terrain/river never enters it.
    public static partial class SkirmishApk
    {
        [Serializable] private sealed class ThreeTrail { public ArenaRoute.Point[] points; public float width; }
        [Serializable] private sealed class ThreeTrails { public ThreeTrail[] trails; }

        private static Material ThreePaint()
        {
            var path = Generated + "/ThreeLanePaint.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Require<Shader>("Assets/Rubezh/Art/MapPaint.shader");
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat,path); }
            else mat.shader = shader;
            mat.SetFloat("_Cull",0f);
            mat.SetFloat("_StoneDetail",.72f);
            mat.SetFloat("_Smoothness",.13f);
            mat.enableInstancing = false;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void CreateThreeLaneArt(SkirmishView view, SkirmishView.Map map)
        {
            if (map.layout_version is not (3 or 4) || map.towers.Length != 18 || map.obstacles.Length != 8 ||
                map.stones.Length != 4 || map.brushes.Length != 16 || map.side_camps?.sites?.Length != 8)
                throw new BuildFailedException("Incomplete three-lane battle layout.");
            ArenaRoute.ValidateThree(map.routes);
            var paint = ThreePaint();
            var root = new GameObject("Three-lane original battlefield");
            CreateThreeGround(root, map, paint);
            view.creepPrefabs = new[] { RequireCreep("creep_blue"), RequireCreep("creep_red") };
            view.structureMarkers = new GameObject[map.towers.Length + 2];
            for (int i = 0; i < map.towers.Length; i++)
            {
                var t = map.towers[i];
                view.structureMarkers[i] = ThreeStructure(root, "Tower-" + i, t.pos[0], t.pos[1],t.team,t.radius,false,paint);
            }
            view.structureMarkers[map.towers.Length] = ThreeStructure(root,"BlueCore",-map.core_x,-map.core_z,0,map.core_radius,true,paint);
            view.structureMarkers[map.towers.Length+1] = ThreeStructure(root,"RedCore",map.core_x,map.core_z,1,map.core_radius,true,paint);
            foreach (var s in map.stones)
            {
                var stone = PlaceMapArt(s.kind=="heal" ? "healing_stone" : "speed_stone",s.pos,paint);
                stone.transform.SetParent(root.transform,true);
                // The original crystal plinth is 1.12 m wide radially;
                // match its playable footprint without shrinking its height.
                // The exact source mesh bound is checked by test_map_three_lane.
                const float authoredStoneRadius = 1.13f;
                float fit = s.radius / authoredStoneRadius;
                stone.transform.localScale = Vector3.Scale(stone.transform.localScale,new Vector3(fit,1f,fit));
            }
            view.guardianModel = PlaceMapArt("guardian_sculpt", map.strazh.pos, null);
            foreach (var a in view.guardianModel.GetComponentsInChildren<Animation>(true)) a.playAutomatically = false;
            CreateGuardianCourt(map.strazh.pos, paint, .58f);
            CreateThreeWoodland(root,map,paint);
            Debug.Log("THREE_LANE_ART_OK: 3 routed lanes, 18 towers, 2 cores, 8 camps, 16 brush zones, 8 verified visible collision perimeters");
        }

        private static float GroundElevation(float x,float z,SkirmishView.Map map)
        {
            float outside = Mathf.Max(Mathf.Abs(x)-map.half_width,Mathf.Abs(z)-map.half_length);
            // Simulation assumes a flat play surface; raised terrain only
            // exists out of bounds. Obstacle islands use separate matched art.
            return -.12f + Mathf.Clamp01(outside/4f)*(.45f+.35f*Mathf.Abs(Mathf.Sin(x*.42f+z*.22f)));
        }

        private static void GroundTriangle(LandscapeMesh m, Vector3 a,Vector3 b,Vector3 c,Color color)
        {
            m.Triangle(a,b,c,color,color,color);
        }

        private static void GroundCell(GameObject root,string name,LandscapeMesh data,Material material)
        {
            var mesh=data.Build(name);
            mesh.RecalculateTangents();
            var path=Generated+"/ThreeLane-"+name+".asset";
            var prev=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(prev==null) AssetDatabase.CreateAsset(mesh,path);
            else { EditorUtility.CopySerialized(mesh,prev); UnityEngine.Object.DestroyImmediate(mesh); mesh=prev; }
            var go=new GameObject(name);
            go.transform.SetParent(root.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;renderer.receiveShadows=true;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
        }

        private static void CreateThreeGround(GameObject root, SkirmishView.Map map, Material paint)
        {
            const string mapPort=Imported+"ports/unity/Art/Map/";
            var soil=NewTerrainPbr("ThreeForest","forest",RequireMapTexture(mapPort+"meadow.png"),0,.07f,.84f,.48f);
            var lane=NewTerrainPbr("ThreePaving","pavers",RequireMapTexture(mapPort+"sandstone.png"),0,.15f,.84f,.57f);
            var path=NewTerrainPbr("ThreeJunglePath","lane",RequirePbrTexture(LaneAlbedo,false,true),0,.05f,.82f,.48f);
            var baseStone=NewTerrainPbr("ThreeBaseStone","moss",RequireMapTexture(mapPort+"basalt.png"),0,.13f,.64f,.58f);
            float hx=map.half_width+7f,hz=map.half_length+7f;
            // Each quadrant is a bounded independent mesh, not a single huge
            // terrain renderer; the battle ground itself remains entirely flat.
            for(int sx=-1;sx<=1;sx+=2)
            for(int sz=-1;sz<=1;sz+=2)
            {
                var ground=new LandscapeMesh();
                const int nx=24,nz=30;
                for(int i=0;i<nx;i++)
                for(int j=0;j<nz;j++)
                {
                    float x0=(sx<0?-hx:0)+hx*i/nx,x1=(sx<0?-hx:0)+hx*(i+1)/nx;
                    float z0=(sz<0?-hz:0)+hz*j/nz,z1=(sz<0?-hz:0)+hz*(j+1)/nz;
                    var a=new Vector3(x0,GroundElevation(x0,z0,map),z0);
                    var b=new Vector3(x0,GroundElevation(x0,z1,map),z1);
                    var c=new Vector3(x1,GroundElevation(x1,z1,map),z1);
                    var e=new Vector3(x1,GroundElevation(x1,z0,map),z0);
                    float v=.79f+.12f*Mathf.Sin((x0+x1)*.7f+z0*.2f)*Mathf.Cos(z1*.45f);
                    var color=new Color(.64f*v,.82f*v,.65f*v);
                    GroundTriangle(ground,a,b,c,color);GroundTriangle(ground,a,c,e,color);
                }
                GroundCell(root,"Forest-"+sx+"-"+sz,ground,soil);
            }
            for(int i=0;i<map.routes.Length;i++)
                Ribbon(root,"Lane-"+map.routes[i].id,map.routes[i].points,map.routes[i].width,-.04f,
                    lane, new Color(.84f,.83f,.72f));
            var trails=JsonUtility.FromJson<ThreeTrails>(Require<TextAsset>(mapPort+"arena_three_minimap.json").text);
            if(trails==null||trails.trails.Length!=map.routes.Length+map.side_paths.Length)
                throw new BuildFailedException("Map minimap/trail geometry mismatch.");
            for(int i=map.routes.Length;i<trails.trails.Length;i++)
                Ribbon(root,"Jungle-"+i,trails.trails[i].points,trails.trails[i].width,-.062f,path,new Color(.72f,.67f,.55f));

            for(int team=0;team<2;team++)
            {
                var center = map.Core(team);
                Disk(root,"Base-"+team,center.X,center.Y,4.7f,.005f,baseStone,new Color(.63f,.66f,.66f));
            }
            for(int i=0;i<map.stones.Length;i++)
            {
                var s=map.stones[i];
                Disk(root,"Camp-"+i,s.pos[0],s.pos[1],2.65f,-.025f,path,new Color(.69f,.63f,.49f));
            }
            int minor = 0;
            foreach (var camp in map.side_camps.sites)
                if (camp.reward == "minor")
                    Disk(root,"MinorCamp-"+(minor++),camp.center[0],camp.center[1],1.6f,-.025f,path,new Color(.58f,.57f,.44f));
            Disk(root,"GuardianCourt",map.strazh.pos[0],map.strazh.pos[1],4f,-.016f,baseStone,
                new Color(.70f,.69f,.55f));
            Disk(root,"SpiritCourt",-map.strazh.pos[0],-map.strazh.pos[1],3.0f,-.016f,baseStone,new Color(.53f,.68f,.63f));
        }

        private static Vector2 P(ArenaRoute.Point p) => new Vector2(p.x,p.y);
        private static Vector2 Perpendicular(Vector2 d) => new Vector2(-d.y,d.x);
        private static Vector3 OnGround(Vector2 v,float y) => new Vector3(v.x,y,v.y);

        private static void Ribbon(GameObject root,string name,ArenaRoute.Point[] points,
            float width,float y,Material material,Color color)
        {
            if(points.Length<2)throw new BuildFailedException("Empty route ribbon.");
            var left=new Vector3[points.Length]; var right=new Vector3[points.Length];
            for(int i=0;i<points.Length;i++)
            {
                var at=P(points[i]);
                Vector2 before=i>0?(at-P(points[i-1])).normalized:(P(points[1])-at).normalized;
                Vector2 after=i+1<points.Length?(P(points[i+1])-at).normalized:before;
                var miter=(Perpendicular(before)+Perpendicular(after)).normalized;
                float scale=width*.5f/Mathf.Max(.55f,Vector2.Dot(miter,Perpendicular(after)));
                left[i]=OnGround(at+miter*scale,y);
                right[i]=OnGround(at-miter*scale,y);
            }
            var mesh=new LandscapeMesh();
            for(int i=0;i<points.Length-1;i++)
            {
                GroundTriangle(mesh,left[i],left[i+1],right[i+1],color);
                GroundTriangle(mesh,left[i],right[i+1],right[i],color);
            }
            GroundCell(root,name,mesh,material);
        }

        private static void Disk(GameObject root,string name,float x,float z,float radius,float y,Material material,Color color)
        {
            var m=new LandscapeMesh();var center=new Vector3(x,y,z);
            for(int i=0;i<48;i++)
                GroundTriangle(m,center,Polar(center,radius,(i+1)*Mathf.PI/24f,0),Polar(center,radius,i*Mathf.PI/24f,0),color);
            GroundCell(root,name,m,material);
        }

        // Sculpted bevel rings, recessed bands, pillars and faction crystal.
        // Generated from original local parameters rather than external models.
        private static void Lathe(LandscapeMesh m,Vector3 center,float[] levels,float[] radii,Color[] colors,int sides=16)
        {
            for(int j=0;j<levels.Length-1;j++)
                for(int i=0;i<sides;i++)
                {
                    float a=2*Mathf.PI*i/sides,b=2*Mathf.PI*(i+1)/sides;
                    m.Quad(Polar(center,radii[j],b,levels[j]),Polar(center,radii[j],a,levels[j]),
                        Polar(center,radii[j+1],a,levels[j+1]),Polar(center,radii[j+1],b,levels[j+1]),colors[j],colors[j+1]);
                }
            int top=levels.Length-1;
            var cap=center+Vector3.up*levels[top];
            for(int i=0;i<sides;i++)
                m.Triangle(cap,Polar(center,radii[top],(i+1)*2*Mathf.PI/sides,levels[top]),
                    Polar(center,radii[top],i*2*Mathf.PI/sides,levels[top]),colors[top],colors[top],colors[top]);
        }

        private static GameObject ThreeStructure(GameObject parent,string name,float x,float z,int team,float radius,bool core,Material paint)
        {
            var root=new GameObject(name);root.transform.SetParent(parent.transform,false);
            root.transform.position=new Vector3(x,-.035f,z);
            var mesh=new LandscapeMesh();
            Color stone0=new Color(.30f,.34f,.34f),stone1=new Color(.54f,.56f,.52f),
                stone2=new Color(.40f,.44f,.42f), bronze=new Color(.61f,.48f,.25f);
            Color gem=team==0?new Color(.14f,.62f,.81f):new Color(.83f,.30f,.23f);
            float h=core?1.08f:.94f;
            var levels=new[]{0f,.12f,.29f,.38f,.56f,1.58f,1.77f,2.02f,2.17f};
            for(int i=0;i<levels.Length;i++)levels[i]*=h;
            var radii=new[]{1f,1f,.88f,.76f,.65f,.48f,.62f,.70f,.58f};
            for(int i=0;i<radii.Length;i++)radii[i]*=radius;
            Lathe(mesh,Vector3.zero,levels,radii,new[]{stone0,stone1,stone2,bronze,stone1,stone2,bronze,stone1,gem});
            // Four stone supports recessed into the footprint: no enlarged
            // silhouette beyond the authoritative structure radius.
            for(int i=0;i<4;i++)
            {
                var at=Polar(Vector3.zero,radius*.61f,i*Mathf.PI*.5f,.24f);
                Lathe(mesh,at,new[]{0f,.16f,1.15f,1.30f},new[]{radius*.22f,radius*.17f,radius*.15f,radius*.20f},
                    new[]{stone0,stone1,stone2,bronze},6);
            }
            Lathe(mesh,Vector3.up*(2.08f*h),new[]{0f,.18f,.67f,.98f},
                new[]{radius*.25f,radius*.39f,radius*.30f,.035f},new[]{gem,gem,Color.Lerp(gem,Color.white,.38f),Color.white},8);
            PersistLandscapeCell(root,name,mesh,paint,true);
            return root;
        }

        // A seven-sided random rock by itself can visibly cover only
        // ~60–95% of the solid circular footprint. Keep its silhouette, but
        // expose the true collision boundary as a raised natural stone foot.
        // This is a geometry readability fix, not a new gameplay obstacle.
        private static void MatchedIsland(LandscapeMesh mesh,Vector3 at,float radius,float height,int seed)
        {
            const int sides=32;
            const float edgeHeight=.08f;
            var dark=new Color(.21f,.25f,.24f);
            var stone=new Color(.34f,.39f,.35f);
            var moss=new Color(.40f,.46f,.29f);
            Lathe(mesh,at,new[]{-.04f,edgeHeight,.16f,.24f},
                new[]{radius,radius,radius*.98f,radius*.86f},
                new[]{dark,stone,stone,moss},sides);
            Rock(mesh,at,radius*.94f,height,seed);

            // Validate actual generated vertices. There must be a complete
            // visible perimeter at the simulation radius; no solid art may
            // protrude beyond it. The model remains render-only.
            var perimeter=new HashSet<int>();
            foreach(var p in mesh.Points)
            {
                var off=p-at;
                float r=Mathf.Sqrt(off.x*off.x+off.z*off.z);
                if(r>radius+.001f)throw new BuildFailedException("Island art exceeds collision radius.");
                if(Mathf.Abs(off.y-edgeHeight)<.001f&&Mathf.Abs(r-radius)<.001f)
                {
                    int sector=Mathf.RoundToInt(Mathf.Atan2(off.z,off.x)*sides/(2f*Mathf.PI));
                    perimeter.Add((sector+sides)%sides);
                }
            }
            if(perimeter.Count!=sides)throw new BuildFailedException("Island collision perimeter not fully represented.");
        }

        private static void CreateThreeWoodland(GameObject root,SkirmishView.Map map,Material paint)
        {
            var foliage=NewMapMaterial(paint,"ThreeCanopy",null,.055f,2.8f,0f,.08f);
            var bark=NewMapMaterial(paint,"ThreeBark",null,0,2.8f,2,.08f);
            bark.SetFloat("_BarkDetail",.74f);bark.SetFloat("_StoneDetail",0);EditorUtility.SetDirty(bark);
            var brush=NewMapMaterial(paint,"ThreeBrush",null,.045f,.8f,0f,.06f);
            foliage.SetFloat("_StoneDetail",0);brush.SetFloat("_StoneDetail",0);
            EditorUtility.SetDirty(foliage);EditorUtility.SetDirty(brush);
            var stone=NewMapMaterial(paint,"ThreeCliff",null,0,1,0f,.09f);
            var brushDetail=NewMapMaterial(paint,"ThreeBrushDetail",null,.045f,.8f,0f,.06f);
            stone.enableInstancing=brushDetail.enableInstancing=false;
            brushDetail.SetFloat("_StoneDetail",0);
            EditorUtility.SetDirty(stone); EditorUtility.SetDirty(brushDetail);
            var forest=new GameObject("Three-lane woodland");forest.transform.SetParent(root.transform,false);
            const string folder=Imported+"prototypes/ratibor_sandbox/assets/rubezh_forest/";
            var cache=new Dictionary<string,GameObject>();
            void Place(string id,Vector3 pos,float yaw,Vector3 scale,Material material,bool cast)
            {
                if(!cache.TryGetValue(id,out var prefab))
                {
                    var path=folder+id+".glb";
                    if(AssetDatabase.LoadAssetAtPath<GameObject>(path)==null)
                        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                    prefab=Require<GameObject>(path);cache.Add(id,prefab);
                }
                var item=PrefabUtility.InstantiatePrefab(prefab,forest.transform) as GameObject;
                if(item==null)throw new BuildFailedException("Missing woodland "+id);
                item.transform.SetLocalPositionAndRotation(pos,Quaternion.Euler(0,yaw,0));item.transform.localScale=scale;
                ApplyPaint(item,material);
                foreach(var collider in item.GetComponentsInChildren<Collider>(true))UnityEngine.Object.DestroyImmediate(collider);
                if(!cast)foreach(var r in item.GetComponentsInChildren<MeshRenderer>(true))r.shadowCastingMode=ShadowCastingMode.Off;
            }
            var rng=new System.Random(14032);
            string[] species={"oak_near","pine_near","amber_near"};
            void Tree(Vector3 at,int index,float scale,bool cast)
            {
                string key=species[index%species.Length];
                float yaw=Unit(rng)*360;
                Place(key+"_wood",at,yaw,Vector3.one*scale,bark,cast);
                Place(key+"_leaf",at,yaw,Vector3.one*scale,foliage,cast);
            }
            // Boundary forests are non-playable scenery, as are the original
            // raised cliffs beyond the hard field limits. No false blockers.
            for(int sign=-1;sign<=1;sign+=2)
                for(int i=0;i<20;i++)
                {
                    float z=-35+i*3.65f, x=sign*(map.half_width+2.2f+Unit(rng)*2.1f);
                    Tree(new Vector3(x,GroundElevation(x,z,map),z),i,.82f+Unit(rng)*.43f,false);
                }
            for(int sign=-1;sign<=1;sign+=2)
                for(int i=0;i<11;i++)
                {
                    float x=-22+i*4.4f,z=sign*(map.half_length+1.6f+Unit(rng)*1.6f);
                    Tree(new Vector3(x,GroundElevation(x,z,map),z),i+1,.95f+Unit(rng)*.29f,false);
                }
            for(int i=0;i<map.obstacles.Length;i++)
            {
                var o=map.obstacles[i];var at=new Vector3(o.pos[0],-.12f,o.pos[1]);
                var mesh=new LandscapeMesh();
                MatchedIsland(mesh,at,o.radius,1.0f+(i%3)*.25f,9001+i);
                PersistLandscapeCell(forest,"MatchedObstacle-"+i,mesh,stone,true);
                Tree(at+Vector3.up*.45f,i,.72f,true);
            }
            var brushCells=new[]{new LandscapeMesh(),new LandscapeMesh(),new LandscapeMesh(),new LandscapeMesh()};
            for(int i=0;i<map.brushes.Length;i++)
            {
                var b=map.brushes[i];var at=new Vector3(b.pos[0],-.10f,b.pos[1]);
                var scale=new Vector3(b.radii[0],1.05f,b.radii[1]);
                Place("brush_wood",at,180,scale,bark,true);
                Place("brush_leaf",at,180,scale,brush,true);
                int cell=(b.pos[0]<0?0:1)+(b.pos[1]<0?0:2);
                BrushDetail(brushCells[cell],b,i,-.10f);
            }
            for(int i=0;i<4;i++)PersistLandscapeCell(forest,"ThreeBrushDetail-"+i,brushCells[i],brushDetail,false);
        }
    }
}
