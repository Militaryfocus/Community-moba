using System;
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

        private static Material JadeMaterial(string name)
        {
            var path=Generated+"/"+name+".mat";
            var shader=Require<Shader>("Assets/Rubezh/Art/"+name+".shader");
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null)
            {
                material=new Material(shader);
                AssetDatabase.CreateAsset(material,path);
            }
            else material.shader=shader;
            material.enableInstancing=name=="JadePaint";
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void BuildJadeRift(SkirmishView view, SkirmishView.Map map)
        {
            if (map.arena_id!="jade_rift" || map.layout_version!=4 || map.towers.Length!=18 ||
                map.obstacles.Length!=48 || map.stones.Length!=4 || map.brushes.Length!=20 ||
                map.side_paths.Length!=20 || map.side_camps?.sites?.Length!=8)
                throw new BuildFailedException("Incomplete Jade Rift layout");
            ArenaRoute.ValidateThree(map.routes);
            var root=new GameObject("Jade Rift battlefield");
            var paint=JadeMaterial("JadePaint");
            var trails=JsonUtility.FromJson<ThreeTrails>(Require<TextAsset>(
                Imported+"ports/unity/Art/Map/arena_three_minimap.json").text);
            if(trails?.trails?.Length!=map.routes.Length+map.side_paths.Length)
                throw new BuildFailedException("Terrain and map trail mismatch");
            var sites=ReadSpiritArtSites();
            var spirit=(sites[0]+sites[1])*.5f;
            var guardian=new Vector2(map.strazh.pos[0],map.strazh.pos[1]);
            BuildJadeFortresses(root,map,view,paint);
            BuildJadeWilds(root,map,view,paint);
            BuildJadeSanctuaries(root,map,spirit,guardian,paint);
            BuildJadeGround(root,map,trails,spirit,guardian);
            BakeRiftLight(root,view);
            ConfigureWildlife(view,spirit,guardian);

            view.creepPrefabs=new[]{RequireCreep("creep_blue"),RequireCreep("creep_red")};
            const string creatures=Imported+"ports/unity/Art/Map/Creatures/";
            view.lordPrefabs=new[]{RequireCreature(creatures,"lord_blue"),RequireCreature(creatures,"lord_red")};
            view.guardianModel=PlaceMapArt("guardian_sculpt",map.strazh.pos,null);
            foreach(var a in view.guardianModel.GetComponentsInChildren<Animation>(true))a.playAutomatically=false;
            if(root.GetComponentsInChildren<Collider>(true).Length!=0 ||
                view.structureMarkers.Length!=20 || view.brushCoverVisuals.Length!=map.brushes.Length)
                throw new BuildFailedException("Visual geometry must match the authored field");
            Debug.Log("THREE_LANE_ART_OK: Jade Rift / 3 lanes, 18 towers, 2 cores, 48 rock bodies, 20 brush zones");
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

        private static Vector2 P(ArenaRoute.Point p) => new Vector2(p.x,p.y);
        private static Vector2 Perpendicular(Vector2 d) => new Vector2(-d.y,d.x);
        private static Vector3 OnGround(Vector2 v,float y) => new Vector3(v.x,y,v.y);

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

    }
}
