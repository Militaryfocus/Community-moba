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
            const string creatures=Imported+"ports/unity/Art/Map/Creatures/";
            view.lordPrefabs=new[]{RequireCreature(creatures,"lord_blue"),RequireCreature(creatures,"lord_red")};
            view.structureMarkers = new GameObject[map.towers.Length + 2];
            var architecture=new Dictionary<string,Mesh>();
            var architectureMaterial=ArchitectureMaterial();
            for (int i = 0; i < map.towers.Length; i++)
            {
                var t = map.towers[i];
                view.structureMarkers[i] = ThreeStructure(root, "Tower-" + i, t.pos[0], t.pos[1],t.team,t.radius,false,architecture,architectureMaterial);
            }
            view.structureMarkers[map.towers.Length] = ThreeStructure(root,"BlueCore",-map.core_x,-map.core_z,0,map.core_radius,true,architecture,architectureMaterial);
            view.structureMarkers[map.towers.Length+1] = ThreeStructure(root,"RedCore",map.core_x,map.core_z,1,map.core_radius,true,architecture,architectureMaterial);
            // Authored buff stone geometry is exactly normalized to radius1.
            foreach(var s in map.stones)
            {
                bool purple=s.kind=="heal";
                ArchitectureProp(root,purple?"Purple buff shrine":"Orange buff shrine",s.pos[0],s.pos[1],s.radius,1f,
                    purple?"shrine_purple":"shrine_orange",purple?2:3,architecture,architectureMaterial);
            }
            CreateExteriorStrongholds(root,map,paint);
            CreateArenaInlays(root,map,paint);
            CreateSolarInlays(root,map,paint);
            view.guardianModel = PlaceMapArt("guardian_sculpt", map.strazh.pos, null);
            foreach (var a in view.guardianModel.GetComponentsInChildren<Animation>(true)) a.playAutomatically = false;
            CreateGuardianCourt(map.strazh.pos, paint, .58f);
            CreateThreeWoodland(root,map,paint,view);
            CreateDawnGardens(root,map,paint);
            Debug.Log("THREE_LANE_ART_OK: 3 routed lanes, 18 towers, 2 cores, 8 camps, 16 brush zones, 8 verified visible collision perimeters");
        }

        private static float GroundElevation(float x,float z,SkirmishView.Map map)
        {
            float outside = Mathf.Max(Mathf.Abs(x)-map.half_width,Mathf.Abs(z)-map.half_length);
            // Simulation assumes a flat play surface; raised terrain only
            // exists out of bounds. Obstacle islands use separate matched art.
            return -.12f + Mathf.Clamp01(outside/4f)*(.45f+.35f*Mathf.Abs(Mathf.Sin(x*.42f+z*.22f)));
        }

        // Painted forest pockets are purely decorative ground tone, blended
        // continuously at vertices. No new terrain height, collider or sight.
        private static Color ForestTone(float x,float z,SkirmishView.Map map)
        {
            var p=new Vector2(x,z);float shade=0;
            foreach(var o in map.obstacles)shade=Mathf.Max(shade,Mathf.Clamp01(1-Vector2.Distance(p,new Vector2(o.pos[0],o.pos[1]))/5.2f));
            foreach(var b in map.brushes)shade=Mathf.Max(shade,.68f*Mathf.Clamp01(1-Vector2.Distance(p,new Vector2(b.pos[0],b.pos[1]))/3.5f));
            foreach(var camp in map.side_camps.sites)shade=Mathf.Max(shade,.46f*Mathf.Clamp01(1-Vector2.Distance(p,new Vector2(camp.center[0],camp.center[1]))/5.4f));
            float boundary=Mathf.Clamp01((Mathf.Max(Mathf.Abs(x),Mathf.Abs(z))-map.half_width+1)/4);
            shade=Mathf.Max(shade,.75f*boundary);
            // Larger mottled soil/moss patches break up the bare green
            // board without extra textures, grass objects or fragment work.
            // Cosine field is point-symmetric; no faction-specific advantage.
            float patch=.5f+.5f*Mathf.Cos(x*.37f+z*.26f)*Mathf.Cos(z*.59f-x*.18f);
            shade=Mathf.Clamp01(shade+patch*.16f);
            // Green open grass and darker organic debris form continuous,
            // non-gameplay material transitions around trees and camp clearings.
            var open=new Color(.62f,.93f,.79f);var deep=new Color(.30f,.63f,.59f);
            var earth=new Color(.66f,.81f,.68f);
            var baseColor=Color.Lerp(open,earth,Mathf.SmoothStep(0f,.40f,patch)*.25f);
            var color=Color.Lerp(baseColor,deep,shade);
            color.a=Mathf.Clamp01(.08f+shade*.90f+patch*.08f);
            return color;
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
            const string realistic=mapPort+"RealisticPBR/";
            const string natural=mapPort+"Rocks/";
            var soil=NewTerrainPbr("ThreeForest","real_forest",RequirePbrTexture(natural+"natural_grass_base.png",false,true),0,.07f,.59f,.61f,realistic);
            soil.SetFloat("_VertexBlend",1f);
            soil.SetTexture("_NormalMap",RequirePbrTexture(natural+"natural_grass_normal.png",true,false,512));
            soil.SetTexture("_ORM",RequirePbrTexture(natural+"natural_grass_orm.png",false,false,512));
            EditorUtility.SetDirty(soil);
            var lane=NewTerrainPbr("ThreePaving","real_paving",soil.mainTexture as Texture2D,0,.15f,.83f,.49f,realistic);
            var path=NewTerrainPbr("ThreeJunglePath","real_trail",soil.mainTexture as Texture2D,0,.05f,.83f,.44f,realistic);
            var baseStone=NewTerrainPbr("ThreeBaseStone","moss",RequireMapTexture(mapPort+"basalt.png"),0,.13f,.64f,.58f);
            // Tile scale is world-metres, not centimetre-size repeated
            // photographic grain; masonry is legible at battle camera height.
            soil.SetTextureScale("_MainTex",new Vector2(.47f,.47f));
            // Match the forest's world-space UVs exactly at the road edges.
            // The original paving and trail texel densities remain independent.
            foreach (var strip in new[] { lane,path })
            {
                strip.SetFloat("_VertexBlend",1f);
                strip.SetTextureScale("_MainTex",soil.GetTextureScale("_MainTex"));
                strip.SetFloat("_DetailScale",(strip==lane ? .38f : .5f)/.47f);
                EditorUtility.SetDirty(strip);
            }
            baseStone.SetTextureScale("_MainTex",new Vector2(.42f,.42f));
            // Shared photographic material sets; organic transition is painted
            // per vertex, not new textures, transparent overlays or geometry rules.
            var campSoil=NewTerrainPbr("NaturalCampClearing","real_trail",RequirePbrTexture(natural+"natural_grass_base.png",false,true),0,.06f,.85f,.48f,realistic);
            var objectiveStone=NewTerrainPbr("NaturalObjectiveCourt","real_paving",RequirePbrTexture(natural+"natural_grass_base.png",false,true),0,.10f,.92f,.61f,realistic);
            foreach(var material in new[]{campSoil,objectiveStone})
            {
                material.SetFloat("_VertexBlend",1f);
                material.SetTextureScale("_MainTex",new Vector2(.47f,.47f));
                EditorUtility.SetDirty(material);
            }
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
                    ground.Triangle(a,b,c,ForestTone(a.x,a.z,map),ForestTone(b.x,b.z,map),ForestTone(c.x,c.z,map));
                    ground.Triangle(a,c,e,ForestTone(a.x,a.z,map),ForestTone(c.x,c.z,map),ForestTone(e.x,e.z,map));
                }
                GroundCell(root,"Forest-"+sx+"-"+sz,ground,soil);
            }
            CreateDistantTerrain(root,map,soil,hx,hz);
            for(int i=0;i<map.routes.Length;i++)
                Ribbon(root,"Lane-"+map.routes[i].id,map.routes[i].points,map.routes[i].width,-.04f,
                    lane, new Color(.84f,.87f,.86f),map);
            var trails=JsonUtility.FromJson<ThreeTrails>(Require<TextAsset>(mapPort+"arena_three_minimap.json").text);
            if(trails==null||trails.trails.Length!=map.routes.Length+map.side_paths.Length)
                throw new BuildFailedException("Map minimap/trail geometry mismatch.");
            for(int i=map.routes.Length;i<trails.trails.Length;i++)
                Ribbon(root,"Jungle-"+i,trails.trails[i].points,trails.trails[i].width,-.062f,path,new Color(.78f,.77f,.65f),map,true);

            for(int team=0;team<2;team++)
            {
                var center = map.Core(team);
                Disk(root,"Base-"+team,center.X,center.Y,4.7f,.005f,baseStone,new Color(.63f,.66f,.66f));
            }
            for(int i=0;i<map.side_camps.sites.Length;i++)
            {
                var camp=map.side_camps.sites[i];
                bool buff=camp.reward=="purple"||camp.reward=="orange";
                OrganicClearing(root,"Natural camp floor-"+i,map,new Vector2(camp.center[0],camp.center[1]),buff?2.75f:1.75f,-.025f,campSoil,new Color(.90f,.82f,.66f),i+31);
            }
            OrganicClearing(root,"Lord shrine worn masonry",map,new Vector2(map.strazh.pos[0],map.strazh.pos[1]),4f,-.016f,objectiveStone,new Color(.86f,.86f,.74f),87);
            var sites=ReadSpiritArtSites();
            var turtleCenter=(sites[0]+sites[1])*.5f;
            OrganicClearing(root,"Turtle sanctuary worn masonry",map,turtleCenter,3.8f,-.016f,objectiveStone,new Color(.78f,.90f,.82f),91);
            Debug.Log("NATURAL_OBJECTIVE_CLEARINGS_OK: eight jungle clearings and two weathered stone sanctuaries, unchanged gameplay centers and radii");
        }

        // A broken, grass-covered boundary avoids rigid painted discs. The
        // centre remains the original flat floor; only the outer visual rim
        // tapers into the terrain. Combat shapes and their inlays are unchanged.
        private static void OrganicClearing(GameObject root,string name,SkirmishView.Map map,Vector2 at,float radius,float y,Material material,Color tint,int seed)
        {
            var mesh=new LandscapeMesh();var center=new Vector3(at.x,y,at.y);
            const int count=48;
            Vector3 Point(float angle,int ring)
            {
                float r=ring==0?radius*.46f:ring==1?radius*(.77f+.035f*Mathf.Cos(angle*5+seed)):
                    radius*(.955f+.045f*Mathf.Cos(angle*7+seed));
                float height=ring==2?-.106f:y;
                return new Vector3(at.x+r*Mathf.Cos(angle),height,at.y+r*Mathf.Sin(angle));
            }
            Color Tone(Vector3 p,int ring)
            {
                if(ring==2)
                {
                    var outer=ForestTone(p.x,p.z,map);outer.a=.04f;return outer;
                }
                var c=Color.Lerp(tint,ForestTone(p.x,p.z,map),ring==1?.24f:.04f);
                c.a=ring==1?.62f:.97f;return c;
            }
            var central=tint;central.a=.98f;
            for(int i=0;i<count;i++)
            {
                float a=i*2*Mathf.PI/count,b=(i+1)*2*Mathf.PI/count;
                var innerA=Point(a,0);var innerB=Point(b,0);
                mesh.Triangle(center,innerB,innerA,central,Tone(innerB,0),Tone(innerA,0));
                for(int ring=0;ring<2;ring++)
                {
                    var a0=Point(a,ring);var b0=Point(b,ring);var a1=Point(a,ring+1);var b1=Point(b,ring+1);
                    mesh.Triangle(a0,b0,b1,Tone(a0,ring),Tone(b0,ring),Tone(b1,ring+1));
                    mesh.Triangle(a0,b1,a1,Tone(a0,ring),Tone(b1,ring+1),Tone(a1,ring+1));
                }
            }
            foreach(var v in mesh.Points)
                if(new Vector2(v.x-at.x,v.z-at.y).magnitude>radius+.001f||v.y>y+.001f||v.y<-.107f)
                    throw new BuildFailedException("Organic clearing exceeds prior floor envelope");
            GroundCell(root,name,mesh,material);
        }

        private static Vector2 P(ArenaRoute.Point p) => new Vector2(p.x,p.y);
        private static Vector2 Perpendicular(Vector2 d) => new Vector2(-d.y,d.x);
        private static Vector3 OnGround(Vector2 v,float y) => new Vector3(v.x,y,v.y);

        private static void Ribbon(GameObject root,string name,ArenaRoute.Point[] points,
            float width,float y,Material material,Color color,SkirmishView.Map map,bool organic=false)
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
            // The authored lane centerline and maximum width are untouched.
            // Break the uniform rectangle into a paved center and a painted
            // weathered edge. Only jungle ribbons vary inside their authored
            // decorative width; every segment end still joins exactly.
            var mesh=new LandscapeMesh();
            Color Paint(Vector3 p, bool outside)
            {
                if(outside)
                {
                    Color margin = ForestTone(p.x,p.z,map);
                    margin.a=0f;
                    return margin;
                }
                Color middle=color;
                float mottling=.5f+.5f*Mathf.Cos(.87f*p.x+.37f*p.z)*Mathf.Cos(.55f*p.z-.26f*p.x);
                middle.a = organic ? .65f+.21f*mottling : .92f+.07f*mottling;
                return middle;
            }
            for(int i=0;i<points.Length-1;i++)
            {
                int sections=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(P(points[i]),P(points[i+1]))/1.6f));
                Vector3[] Cross(int k)
                {
                    float t=k/(float)sections;
                    var l=Vector3.Lerp(left[i],left[i+1],t);var r=Vector3.Lerp(right[i],right[i+1],t);
                    var center=(l+r)*.5f;
                    if(organic&&k>0&&k<sections)
                    {
                        float taper=1f-.10f*(.5f+.5f*Mathf.Cos(center.x*1.6f+center.z*.91f));
                        l=Vector3.Lerp(center,l,taper);r=Vector3.Lerp(center,r,taper);
                    }
                    float fringe=organic ? .29f : .155f;
                    return new[]{l,Vector3.Lerp(l,r,fringe),Vector3.Lerp(r,l,fringe),r};
                }
                var prev=Cross(0);
                for(int k=1;k<=sections;k++)
                {
                    var next=Cross(k);
                    for(int band=0;band<3;band++)
                    {
                        Color a=Paint(prev[band],band==0),b=Paint(next[band],band==0);
                        Color c=Paint(next[band+1],band==2),d=Paint(prev[band+1],band==2);
                        mesh.Triangle(prev[band],next[band],next[band+1],a,b,c);
                        mesh.Triangle(prev[band],next[band+1],prev[band+1],a,c,d);
                    }
                    prev=next;
                }
            }
            GroundCell(root,name,mesh,material);
        }

        private static void Disk(GameObject root,string name,float x,float z,float radius,float y,Material material,Color color)
        {
            var m=new LandscapeMesh();var center=new Vector3(x,y,z);
            // Stone courts fade from worn center to a weathered rim; no
            // additional renderer, surface height or collision radius.
            Color edge=Color.Lerp(color,new Color(.40f,.48f,.36f),.28f);
            for(int i=0;i<48;i++)
            {
                float a=i*Mathf.PI/24f,b=(i+1)*Mathf.PI/24f;
                var innerA=Polar(center,radius*.79f,a,0);var innerB=Polar(center,radius*.79f,b,0);
                var outerA=Polar(center,radius,a,0);var outerB=Polar(center,radius,b,0);
                GroundTriangle(m,center,innerB,innerA,color);
                m.Triangle(innerA,innerB,outerB,color,color,edge);
                m.Triangle(innerA,outerB,outerA,color,edge,edge);
            }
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

        private static Material ArchitectureMaterial()
        {
            var path=Generated+"/ThreeArchitecture.mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader=Require<Shader>("Assets/Rubezh/Art/ArchitecturePaint.shader");
            if(mat==null){mat=new Material(shader);AssetDatabase.CreateAsset(mat,path);}else mat.shader=shader;
            mat.enableInstancing=true;EditorUtility.SetDirty(mat);return mat;
        }

        // Imported original Blender geometry is baked once into a single
        // vertex-colored mesh/material per team and type, not six draws per
        // tower. Vertex alpha is a material class, not transparency.
        private static Mesh ArchitectureMesh(string key,int team,Dictionary<string,Mesh> cache)
        {
            if(cache.TryGetValue(key,out var result))return result;
            var path=Imported+"ports/unity/Art/Map/Architecture/"+key+".glb";
            if(AssetDatabase.LoadAssetAtPath<GameObject>(path)==null)
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            var prefab=Require<GameObject>(path);
            var instance=PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if(instance==null)throw new BuildFailedException("Unable to instantiate original architecture "+key);
            var pieces=new List<Mesh>();var combines=new List<CombineInstance>();
            try
            {
                foreach(var filter in instance.GetComponentsInChildren<MeshFilter>(true))
                {
                    var src=filter.sharedMesh;var renderer=filter.GetComponent<MeshRenderer>();
                    if(src==null||src.subMeshCount!=1||renderer==null||renderer.sharedMaterial==null)
                        throw new BuildFailedException("Invalid architecture mesh/material "+key);
                    string name=renderer.sharedMaterial.name.ToLowerInvariant();
                    Color shade;
                    if(name.Contains("limestone"))shade=new Color(.36f,.40f,.37f,.1f);
                    else if(name.Contains("basalt"))shade=new Color(.085f,.12f,.13f,.2f);
                    else if(name.Contains("brass"))shade=new Color(.48f,.27f,.097f,.4f);
                    else if(name.Contains("enamel"))shade=team switch{0=>new Color(.23f,.43f,.50f,.6f),1=>new Color(.46f,.27f,.25f,.6f),2=>new Color(.33f,.22f,.46f,.6f),_=>new Color(.49f,.28f,.09f,.6f)};
                    else if(name.Contains("crystal"))shade=team switch{0=>new Color(.028f,.46f,.70f,.8f),1=>new Color(.77f,.075f,.035f,.8f),2=>new Color(.42f,.09f,.79f,.8f),_=>new Color(.85f,.24f,.028f,.8f)};
                    else if(name.Contains("inlay"))shade=team switch{0=>new Color(.30f,.81f,.95f,1),1=>new Color(1,.48f,.18f,1),2=>new Color(.76f,.43f,1,1),_=>new Color(1,.67f,.19f,1)};
                    else throw new BuildFailedException("Unknown architecture material "+name);
                    var mesh=UnityEngine.Object.Instantiate(src);pieces.Add(mesh);
                    var colors=new Color[mesh.vertexCount];for(int i=0;i<colors.Length;i++)colors[i]=shade;mesh.colors=colors;
                    combines.Add(new CombineInstance{mesh=mesh,transform=instance.transform.worldToLocalMatrix*filter.transform.localToWorldMatrix});
                }
                if(combines.Count!=6)throw new BuildFailedException("Expected six authored architecture material classes");
                var built=new Mesh{name="Original architecture "+key,indexFormat=IndexFormat.UInt16};
                built.CombineMeshes(combines.ToArray(),true,true,false);
                float radius=0,minY=float.PositiveInfinity,maxY=float.NegativeInfinity;
                foreach(var v in built.vertices)
                {radius=Mathf.Max(radius,new Vector2(v.x,v.z).magnitude);minY=Mathf.Min(minY,v.y);maxY=Mathf.Max(maxY,v.y);}
                if(Mathf.Abs(radius-1)>.002f||minY<-.002f||maxY>3.1f||built.triangles.Length/3>4000)
                    throw new BuildFailedException("Architecture exceeds physical silhouette "+key);
                built.RecalculateBounds();
                var asset=Generated+"/Architecture-"+key+".asset";
                result=AssetDatabase.LoadAssetAtPath<Mesh>(asset);
                if(result==null){AssetDatabase.CreateAsset(built,asset);result=built;}
                else{EditorUtility.CopySerialized(built,result);UnityEngine.Object.DestroyImmediate(built);}
                cache.Add(key,result);
                Debug.Log($"ARENA_ARCHITECTURE_MESH {key} {result.triangles.Length/3} triangles, one material, radial={radius:F4}");
                return result;
            }
            finally
            {
                foreach(var mesh in pieces)UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static GameObject ThreeStructure(GameObject parent,string name,float x,float z,int team,float radius,bool core,
            Dictionary<string,Mesh> cache,Material material)
        {
            string key=(core?"core_":"tower_")+(team==0?"blue":"red");
            return ArchitectureProp(parent,name,x,z,radius,1f,key,team,cache,material);
        }
        private static GameObject ArchitectureProp(GameObject parent,string name,float x,float z,float radius,float height,string key,int palette,
            Dictionary<string,Mesh> cache,Material material)
        {
            var root=new GameObject(name);root.transform.SetParent(parent.transform,false);
            root.transform.position=new Vector3(x,-.035f,z);
            root.transform.localScale=new Vector3(radius,height,radius);
            root.AddComponent<MeshFilter>().sharedMesh=ArchitectureMesh(key,palette,cache);
            var renderer=root.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;renderer.receiveShadows=true;
            renderer.shadowCastingMode=ShadowCastingMode.On;
            return root;
        }

        // The circular simulation footprint must remain visibly bounded.
        // A weathered low stone bed replaces the planter-like smooth ring;
        // every outer sector still marks the exact collision circumference.
        private static void MatchedIsland(LandscapeMesh mesh,Vector3 at,float radius)
        {
            const int sides=32;
            const float edgeHeight=.08f;
            var dark=new Color(.63f,.78f,.49f,.12f);
            var edge=new Color(.83f,.90f,.67f,.36f);
            var stone=new Color(.92f,.90f,.76f,.79f);
            var moss=new Color(.81f,.88f,.65f,.58f);
            Vector3 Shoulder(float a)=>Polar(at,radius*(.905f+.045f*Mathf.Cos(a*7f)),a,.15f+.045f*Mathf.Sin(a*5f));
            Vector3 Top(float a)=>Polar(at,radius*(.73f+.07f*Mathf.Sin(a*6f)),a,.22f+.055f*Mathf.Cos(a*7f));
            var core=at+Vector3.up*.21f;
            for(int i=0;i<sides;i++)
            {
                float a=i*2f*Mathf.PI/sides,b=(i+1)*2f*Mathf.PI/sides;
                var lowA=Polar(at,radius,a,-.04f);var lowB=Polar(at,radius,b,-.04f);
                var edgeA=Polar(at,radius,a,edgeHeight);var edgeB=Polar(at,radius,b,edgeHeight);
                mesh.Quad(lowB,lowA,edgeA,edgeB,dark,edge);
                mesh.Quad(edgeB,edgeA,Shoulder(a),Shoulder(b),edge,moss);
                mesh.Quad(Shoulder(b),Shoulder(a),Top(a),Top(b),moss,stone);
                mesh.Triangle(core,Top(b),Top(a),moss,stone,stone);
            }
            // The textured natural rock cluster is built separately, within
            // this same verified circumference. The collision foot remains.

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

        private static void CreateThreeWoodland(GameObject root,SkirmishView.Map map,Material paint,SkirmishView view)
        {
            var foliage=NewMapMaterial(paint,"ThreeCanopy",null,.055f,2.8f,0f,.08f);
            var bark=NewMapMaterial(paint,"ThreeBark",null,0,2.8f,2,.08f);
            bark.SetFloat("_BarkDetail",.74f);bark.SetFloat("_StoneDetail",0);EditorUtility.SetDirty(bark);
            var brush=NewMapMaterial(paint,"ThreeBrush",null,.045f,.8f,0f,.06f);
            foliage.SetFloat("_StoneDetail",0);brush.SetFloat("_StoneDetail",0);
            EditorUtility.SetDirty(foliage);EditorUtility.SetDirty(brush);
            const string rockSurfaces=Imported+"ports/unity/Art/Map/Rocks/";
            var stone=NewTerrainPbr("ThreeCliffFoot","natural_lichen",RequirePbrTexture(rockSurfaces+"natural_grass_base.png",false,true),0,.10f,.88f,.61f,rockSurfaces,512);
            stone.SetFloat("_VertexBlend",1f);
            stone.SetTextureScale("_MainTex",new Vector2(.65f,.65f));
            var brushDetail=NewMapMaterial(paint,"ThreeBrushDetail",null,.045f,.8f,0f,.06f);
            stone.enableInstancing=brushDetail.enableInstancing=false;
            brushDetail.SetFloat("_StoneDetail",0);
            EditorUtility.SetDirty(stone); EditorUtility.SetDirty(brushDetail);
            var forest=new GameObject("Three-lane woodland");forest.transform.SetParent(root.transform,false);
            const string folder=Imported+"prototypes/ratibor_sandbox/assets/rubezh_forest/";
            const string nearFolder=Imported+"ports/unity/Art/Map/Foliage/";
            var cache=new Dictionary<string,GameObject>();
            GameObject Place(string id,Vector3 pos,float yaw,Vector3 scale,Material material,bool cast)
            {
                if(!cache.TryGetValue(id,out var prefab))
                {
                    var path=(id.StartsWith("arena_",StringComparison.Ordinal)?nearFolder:folder)+id+".glb";
                    if(AssetDatabase.LoadAssetAtPath<GameObject>(path)==null)
                        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                    prefab=Require<GameObject>(path);cache.Add(id,prefab);
                }
                var item=PrefabUtility.InstantiatePrefab(prefab,forest.transform) as GameObject;
                if(item==null)throw new BuildFailedException("Missing woodland "+id);
                item.transform.SetLocalPositionAndRotation(pos,Quaternion.Euler(0,yaw,0));item.transform.localScale=scale;
                if(material!=null)ApplyPaint(item,material);
                foreach(var collider in item.GetComponentsInChildren<Collider>(true))UnityEngine.Object.DestroyImmediate(collider);
                if(!cast)foreach(var r in item.GetComponentsInChildren<MeshRenderer>(true))r.shadowCastingMode=ShadowCastingMode.Off;
                return item;
            }
            Material TreeMaterial(string kind,bool cutout)
            {
                var path=Generated+"/Jacaranda-"+kind+".mat";
                var shader=Require<Shader>("Assets/Rubezh/Art/JacarandaFoliage.shader");
                var material=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(material==null){material=new Material(shader);AssetDatabase.CreateAsset(material,path);}
                else material.shader=shader;
                var prefix=nearFolder+"jacaranda_"+kind+"_";
                material.SetTexture("_MainTex",RequirePbrTexture(prefix+"albedo.png",false,true,cutout?1024:512,cutout));
                material.SetTexture("_NormalMap",RequirePbrTexture(prefix+"normal.png",true,false,512));
                material.SetTexture("_ORM",RequirePbrTexture(prefix+"orm.png",false,false,512));
                material.SetFloat("_Cull",cutout?0f:2f);
                material.SetFloat("_Cutoff",cutout?.44f:.01f);
                material.enableInstancing=true;EditorUtility.SetDirty(material);
                return material;
            }
            var treeLeaves=TreeMaterial("leaves",true);
            var treeTrunk=TreeMaterial("trunk",false);
            var treeBranches=TreeMaterial("branches",false);
            var rng=new System.Random(14032);
            void Tree(Vector3 at,int index,float scale,bool cast)
            {
                float yaw=Unit(rng)*360;
                // Preserve the simulation's footprint and original positions. Trees are visual-only.
                var item=Place("arena_jacaranda_mobile",at,yaw,Vector3.one*(scale*(cast?.58f:.79f)),null,cast);
                Transform near=null,far=null;
                foreach(var t in item.GetComponentsInChildren<Transform>(true))
                {
                    if(t.name=="NearGeometry")near=t;
                    if(t.name=="FarGeometry")far=t;
                }
                if(near==null||far==null)throw new BuildFailedException("Jacaranda LOD hierarchy missing");
                var nearRenderers=near.GetComponentsInChildren<Renderer>(true);
                var farRenderers=far.GetComponentsInChildren<Renderer>(true);
                if(nearRenderers.Length!=3||farRenderers.Length!=2)throw new BuildFailedException("Jacaranda LOD mesh count mismatch");
                foreach(var renderer in item.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Transform t=renderer.transform; Material material=null;
                    while(t!=null&&t!=item.transform)
                    {
                        if(t.name.IndexOf("foliage",StringComparison.OrdinalIgnoreCase)>=0){material=treeLeaves;break;}
                        if(t.name.IndexOf("trunk",StringComparison.OrdinalIgnoreCase)>=0){material=treeTrunk;break;}
                        if(t.name.IndexOf("branches",StringComparison.OrdinalIgnoreCase)>=0){material=treeBranches;break;}
                        t=t.parent;
                    }
                    if(material==null)throw new BuildFailedException("Unidentified Jacaranda renderer "+renderer.name);
                    renderer.sharedMaterial=material;
                }
                if(cast)
                {
                    var lod=item.AddComponent<LODGroup>();
                    lod.SetLODs(new[]{new LOD(.065f,nearRenderers),new LOD(.012f,farRenderers)});
                    lod.RecalculateBounds();
                }
                else
                {
                    // The non-playable ridge always uses the same far meshes.
                    // Strip, rather than serialize, three unused renderers and
                    // their transforms for every exterior tree. Keep shared
                    // mesh/material references and GPU instancing intact.
                    PrefabUtility.UnpackPrefabInstance(item,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
                    UnityEngine.Object.DestroyImmediate(near.gameObject);
                    if(item.GetComponentsInChildren<MeshRenderer>(true).Length!=2 ||
                        far.GetComponentsInChildren<MeshRenderer>(false).Length!=2)
                        throw new BuildFailedException("Incomplete exterior canopy");
                }
            }
            bool NearExteriorGate(float x,float z)
            {
                // Leave the actual masonry facade and both gate silhouettes
                // open. Existing forest beyond remains wild and non-playable.
                for(int sign=-1;sign<=1;sign+=2)
                {
                    if(Mathf.Abs(x-sign*(map.half_width+2.65f))<2.1f&&z*sign>map.half_length-10.3f&&z*sign<map.half_length+5.0f)return true;
                    if(Mathf.Abs(z-sign*(map.half_length+2.65f))<2.1f&&x*sign>map.half_width-10.3f&&x*sign<map.half_width+5.0f)return true;
                    if(Vector2.Distance(new Vector2(x,z),new Vector2(sign*(map.half_width+4f),sign*(map.half_length+4f)))<3.15f)return true;
                }
                return false;
            }
            // Boundary forests are non-playable scenery, as are the original
            // raised cliffs beyond the hard field limits. No false blockers.
            for(int sign=-1;sign<=1;sign+=2)
                for(int i=0;i<20;i++)
                {
                    float reach=map.half_length+4.8f;
                    float z=Mathf.Clamp(-reach+i*2*reach/19f+(Unit(rng)-.5f)*1.6f,-reach,reach);
                    float x=sign*(map.half_width+3.0f+Unit(rng)*1.8f);
                    if(!NearExteriorGate(x,z))Tree(new Vector3(x,GroundElevation(x,z,map),z),i,.76f+Unit(rng)*.49f,false);
                }
            for(int sign=-1;sign<=1;sign+=2)
                for(int i=0;i<11;i++)
                {
                    float reach=map.half_width-2.0f;
                    float x=Mathf.Clamp(-reach+i*2*reach/10f+(Unit(rng)-.5f)*1.9f,-reach,reach);
                    float z=sign*(map.half_length+3.0f+Unit(rng)*1.8f);
                    if(!NearExteriorGate(x,z))Tree(new Vector3(x,GroundElevation(x,z,map),z),i+1,.80f+Unit(rng)*.45f,false);
                }
            // Sparse far-LOD canopy on the outer ridge gives the forest
            // depth without near-mesh shadows or additional gameplay cover.
            for(int side=0;side<4;side++)for(int j=0;j<4;j++)
            {
                bool alongZ=side<2;float sign=side%2==0?-1f:1f;
                float along=(alongZ?map.half_length:map.half_width)*(-.82f+j*.54f+.06f*Mathf.Cos(j+side));
                float depth=13.8f+1.6f*Mathf.Sin(j*1.6f+side);
                float x=alongZ?sign*(map.half_width+depth):along;
                float z=alongZ?along:sign*(map.half_length+depth);
                Tree(new Vector3(x,DistantElevation(x,z,map),z),j,.86f+.12f*Mathf.Cos(j*2.7f+side),false);
            }
            var rocks=new NaturalRockCatalog();
            CreateExteriorRockwork(forest,map,rocks);
            for(int i=0;i<map.obstacles.Length;i++)
            {
                var o=map.obstacles[i];var at=new Vector3(o.pos[0],-.12f,o.pos[1]);
                var mesh=new LandscapeMesh();
                MatchedIsland(mesh,at,o.radius);
                PersistLandscapeCell(forest,"MatchedObstacle-"+i,mesh,stone,true);
                CreateNaturalIslandRocks(forest,rocks,i,at,o.radius);
                Tree(at+Vector3.up*.45f,i,.72f,true);
            }
            Material CoverMaterial(bool foliage)
            {
                var key=Generated+(foliage?"/Understory-leaves.mat":"/Understory-stems.mat");
                var shader=Require<Shader>("Assets/Rubezh/Art/UnderstoryFoliage.shader");
                var mat=AssetDatabase.LoadAssetAtPath<Material>(key);
                if(mat==null){mat=new Material(shader);AssetDatabase.CreateAsset(mat,key);}
                else mat.shader=shader;
                if(foliage)
                {
                    mat.SetTexture("_MainTex",RequirePbrTexture(nearFolder+"understory_albedo.png",false,true,1024,true));
                    mat.SetTexture("_NormalMap",RequirePbrTexture(nearFolder+"understory_normal.png",true,false));
                    mat.SetTexture("_ORM",RequirePbrTexture(nearFolder+"understory_orm.png",false,false));
                }
                mat.SetColor("_Tint",foliage?Color.white:new Color(.15f,.11f,.06f));
                mat.SetFloat("_Cull",foliage?0f:2f);
                mat.SetFloat("_Cutoff",foliage?.44f:.01f);
                mat.SetFloat("_Wind",foliage?.018f:.009f);
                mat.SetFloat("_CoverReveal",1f);
                mat.enableInstancing=true;EditorUtility.SetDirty(mat);
                return mat;
            }
            var coverLeaves=CoverMaterial(true);
            var coverStems=CoverMaterial(false);
            view.brushCoverVisuals=new BrushCoverVisual[map.brushes.Length];
            for(int i=0;i<map.brushes.Length;i++)
            {
                var b=map.brushes[i];var at=new Vector3(b.pos[0],-.10f,b.pos[1]);
                // Fit exactly within original authoritative ellipse. Foliage height exceeds
                // the 2.625m actor HUD anchor: visual concealment covers a full hero.
                bool alternate=(i/2)%2!=0;
                var scale=new Vector3(b.radii[0],alternate?2.16f:2.30f,b.radii[1]);
                var item=Place(alternate?"arena_understory_b":"arena_understory_a",at,0,scale,null,true);
                item.name="Tactical cover-"+i;
                Transform near=null,far=null;
                foreach(var t in item.GetComponentsInChildren<Transform>(true))
                {
                    if(t.name=="NearGeometry")near=t;
                    if(t.name=="FarGeometry")far=t;
                }
                if(near==null||far==null)throw new BuildFailedException("Understory LOD hierarchy missing");
                var nr=near.GetComponentsInChildren<Renderer>(true);var fr=far.GetComponentsInChildren<Renderer>(true);
                if(nr.Length!=2||fr.Length!=2)throw new BuildFailedException("Understory mesh count");
                var renderers=item.GetComponentsInChildren<Renderer>(true);
                foreach(var renderer in renderers)
                {
                    bool stem=renderer.name.IndexOf("stems",StringComparison.OrdinalIgnoreCase)>=0;
                    renderer.sharedMaterial=stem?coverStems:coverLeaves;
                    if(stem)renderer.shadowCastingMode=ShadowCastingMode.Off;
                }
                // Distant leaf shadows add alpha overdraw but no useful tactical cues.
                foreach(var renderer in fr)renderer.shadowCastingMode=ShadowCastingMode.Off;
                var lod=item.AddComponent<LODGroup>();
                lod.SetLODs(new[]{new LOD(.095f,nr),new LOD(.018f,fr)});lod.RecalculateBounds();
                var cover=item.AddComponent<BrushCoverVisual>();
                cover.Configure(new Vector2(b.pos[0],b.pos[1]),new Vector2(b.radii[0],b.radii[1]),renderers);
                view.brushCoverVisuals[i]=cover;
            }
            CreateLowForestFloor(forest,map);
        }
    }
}
