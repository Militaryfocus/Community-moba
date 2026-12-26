using System;
using System.Collections.Generic;
using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // The real stone modules replace decorative turret-like silhouettes.
        // They are entirely outside the canonical field, not new barriers or
        // functional towers, and use only two shared photographed materials.
        private sealed class NaturalFortCatalog
        {
            private const string Folder=Imported+"ports/unity/Art/Map/Fort/";
            private readonly Dictionary<string,(Mesh mesh,Matrix4x4 local)[]> sources=new();
            public readonly Material Wall=Surface("wall"),Trim=Surface("trim");
            private static Material Surface(string name)
            {
                var path=Generated+"/Fort-"+name+".mat";
                var mat=AssetDatabase.LoadAssetAtPath<Material>(path);var shader=Require<Shader>("Assets/Rubezh/Art/NaturalRockSurface.shader");
                if(mat==null){mat=new Material(shader);AssetDatabase.CreateAsset(mat,path);}else mat.shader=shader;
                mat.SetTexture("_MainTex",RequirePbrTexture(Folder+"fort_"+name+"_albedo.png",false,true,name=="trim"?512:1024));
                mat.SetTexture("_NormalMap",RequirePbrTexture(Folder+"fort_"+name+"_normal.png",true,false,512));
                mat.SetTexture("_ORM",RequirePbrTexture(Folder+"fort_"+name+"_orm.png",false,false,512));
                mat.enableInstancing=false;EditorUtility.SetDirty(mat);return mat;
            }
            public void Add(string name,Vector3 position,float yaw,Vector3 scale,List<CombineInstance> walls,List<CombineInstance> trims)
            {
                if(!sources.TryGetValue(name,out var src))
                {
                    string path=Folder+"arena_fort_"+name+".glb";
                    if(AssetDatabase.LoadAssetAtPath<GameObject>(path)==null)AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                    var prefab=Require<GameObject>(path);var filters=prefab.GetComponentsInChildren<MeshFilter>(true);
                    if(filters.Length!=2)throw new BuildFailedException("Fort expected two original material parts: "+name);
                    src=new (Mesh mesh,Matrix4x4 local)[2];
                    foreach(var f in filters)
                    {
                        int index=f.name.IndexOf("TRIM",StringComparison.OrdinalIgnoreCase)>=0?1:f.name.IndexOf("WALL",StringComparison.OrdinalIgnoreCase)>=0?0:-1;
                        if(index<0||src[index].mesh!=null||f.sharedMesh==null||f.sharedMesh.subMeshCount!=1)throw new BuildFailedException("Unrecognized fortress surface: "+name);
                        var local=prefab.transform.worldToLocalMatrix*f.transform.localToWorldMatrix;
                        foreach(var raw in f.sharedMesh.vertices)
                        {
                            var v=local.MultiplyPoint3x4(raw);
                            if(new Vector2(v.x,v.z).magnitude>1.003f||v.y<-.003f||v.y>1.003f)
                                throw new BuildFailedException("Fort source normalization changed: "+name);
                        }
                        src[index]=(f.sharedMesh,local);
                    }
                    if(src[0].mesh==null||src[1].mesh==null||src[0].mesh.GetIndexCount(0)/3+src[1].mesh.GetIndexCount(0)/3>3000)
                        throw new BuildFailedException("Invalid fortress mobile budget: "+name);
                    sources.Add(name,src);
                }
                var tx=Matrix4x4.TRS(position,Quaternion.Euler(0,yaw,0),scale);
                walls.Add(new CombineInstance{mesh=src[0].mesh,transform=tx*src[0].local});
                trims.Add(new CombineInstance{mesh=src[1].mesh,transform=tx*src[1].local});
            }
        }
        private static void CreateExteriorStrongholds(GameObject root,SkirmishView.Map map,Material paint)
        {
            var catalog=new NaturalFortCatalog();var pennants=new LandscapeMesh();
            var flagMaterial=NewMapMaterial(paint,"ExteriorFactionPennants",null,0,1,0f,.12f);
            flagMaterial.SetFloat("_Cull",0f);flagMaterial.SetFloat("_StoneDetail",0);flagMaterial.enableInstancing=false;EditorUtility.SetDirty(flagMaterial);
            uint triangles=0;
            for(int team=0;team<2;team++)
            {
                float sign=team==0?-1f:1f;
                var walls=new List<CombineInstance>();var trims=new List<CombineInstance>();
                Vector3 At(float x,float z)=>new Vector3(sign*x,GroundElevation(sign*x,sign*z,map)-.15f,sign*z);
                // Long X is the source wall and gate axis. Both facades mirror
                // the other team and contain deliberately visible gateway gaps.
                catalog.Add("round",At(map.half_width+4f,map.half_length+4f),team*180f,new Vector3(2.15f,2.7f,2.15f),walls,trims);
                for(int side=0;side<2;side++)
                {
                    bool xSide=side==0;float across=(xSide?map.half_width:map.half_length)+2.65f;
                    float length=xSide?map.half_length:map.half_width;
                    Vector3 OnSide(float along)=>xSide?At(across,along):At(along,across);
                    float yaw=xSide?90f:0f;
                    catalog.Add("gate",OnSide(length-2f),yaw+team*180f,new Vector3(2.35f,2.5f,2.35f),walls,trims);
                    catalog.Add("wall",OnSide(length+1.05f),yaw+team*180f,new Vector3(1.32f,2.25f,1.32f),walls,trims);
                    catalog.Add("wall",OnSide(length-6.7f),yaw+team*180f,new Vector3(2.62f,2.25f,2.62f),walls,trims);
                    // A small original faction pennant follows the inner face
                    // of a wall. It is an aesthetic team accent, never a marker.
                    Vector3 face=OnSide(length-6.7f);Vector3 inwards=xSide?new Vector3(-sign,0,0):new Vector3(0,0,-sign);
                    Vector3 acrossFace=xSide?Vector3.forward:Vector3.right;face+=inwards*.49f+Vector3.up*1.72f;
                    Color c=team==0?new Color(.14f,.38f,.76f):new Color(.78f,.21f,.17f);Color gold=new Color(.83f,.65f,.29f);
                    var tl=face-acrossFace*.34f;var tr=face+acrossFace*.34f;
                    var bl=tl-Vector3.up*.83f+inwards*.022f;var br=tr-Vector3.up*.83f+inwards*.022f;
                    var tip=face-Vector3.up*1.08f+inwards*.05f;
                    pennants.Quad(tl,tr,br,bl,c,c);pennants.Triangle(bl,br,tip,c,c,c);
                    pennants.Quad(tl+Vector3.up*.04f,tr+Vector3.up*.04f,tr,tl,gold,gold);
                }
                bool Outside(Vector3 p)=>Mathf.Abs(p.x)>map.half_width+.025f||Mathf.Abs(p.z)>map.half_length+.025f;
                foreach(var part in walls)triangles+=part.mesh.GetIndexCount(0)/3;
                foreach(var part in trims)triangles+=part.mesh.GetIndexCount(0)/3;
                // Existing geometry batching also validates every real transformed vertex.
                NaturalRockBatch(root,"Exterior fortress masonry-"+team,walls,catalog.Wall,false,Outside);
                NaturalRockBatch(root,"Exterior fortress trim-"+team,trims,catalog.Trim,false,Outside);
            }
            foreach(var p in pennants.Points)if(Mathf.Abs(p.x)<=map.half_width+.025f&&Mathf.Abs(p.z)<=map.half_length+.025f)
                throw new BuildFailedException("Exterior pennant overlaps battle space");
            GroundCell(root,"Exterior faction pennants",pennants,flagMaterial);
            if(triangles>11000)throw new BuildFailedException("Exterior fortress triangle budget exceeded");
            Debug.Log($"NATURAL_EXTERIOR_FORT_OK: 2 mirrored gate fortresses, {triangles} triangles, 4 material batches, outside gameplay bounds");
        }
    }
}
