using System;
using System.Collections.Generic;
using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // The entire playable ground and the existing 7 m rim are unchanged.
        // Eight render-only cells extend past the widest supported battle view.
        private const float ExteriorExtra=27f;
        private static float DistantElevation(float x,float z,SkirmishView.Map map)
        {
            float reach=Mathf.Max(Mathf.Abs(x)-map.half_width,Mathf.Abs(z)-map.half_length);
            float t=Mathf.Clamp01((reach-7f)/8f);
            float rise=Mathf.SmoothStep(0f,1f,t);
            float broad=.5f+.5f*Mathf.Cos(x*.17f+z*.13f)*Mathf.Cos(z*.21f-x*.11f);
            float ridge=.5f+.5f*Mathf.Cos(x*.39f-z*.24f);
            return GroundElevation(x,z,map)+rise*(.85f+1.65f*broad+.58f*ridge);
        }
        private static Color DistantTone(float x,float z,SkirmishView.Map map)
        {
            float reach=Mathf.Max(Mathf.Abs(x)-map.half_width,Mathf.Abs(z)-map.half_length);
            float blend=Mathf.SmoothStep(0f,1f,Mathf.Clamp01((reach-7f)/10f));
            float shade=.5f+.5f*Mathf.Cos(x*.23f-z*.19f)*Mathf.Cos(z*.32f+x*.11f);
            var woodland=Color.Lerp(new Color(.35f,.48f,.28f),new Color(.49f,.56f,.38f),shade);
            return Color.Lerp(ForestTone(x,z,map),woodland,blend);
        }
        private static void CreateDistantTerrain(GameObject parent,SkirmishView.Map map,Material soil,float hx,float hz)
        {
            var xs=new[]{-hx-ExteriorExtra,-hx,hx,hx+ExteriorExtra};
            var zs=new[]{-hz-ExteriorExtra,-hz,hz,hz+ExteriorExtra};
            var countsX=new[]{10,48,10};var countsZ=new[]{10,60,10};
            for(int ix=0;ix<3;ix++)for(int iz=0;iz<3;iz++)
            {
                if(ix==1&&iz==1)continue;
                var cell=new LandscapeMesh();
                Vector3 Vertex(int i,int j)
                {
                    float x=Mathf.Lerp(xs[ix],xs[ix+1],i/(float)countsX[ix]);
                    float z=Mathf.Lerp(zs[iz],zs[iz+1],j/(float)countsZ[iz]);
                    if(Mathf.Abs(x)<hx-.001f&&Mathf.Abs(z)<hz-.001f)
                        throw new BuildFailedException("Exterior terrain overlaps original ground");
                    return new Vector3(x,DistantElevation(x,z,map),z);
                }
                for(int i=0;i<countsX[ix];i++)for(int j=0;j<countsZ[iz];j++)
                {
                    var a=Vertex(i,j);var b=Vertex(i,j+1);var c=Vertex(i+1,j+1);var d=Vertex(i+1,j);
                    cell.Triangle(a,b,c,DistantTone(a.x,a.z,map),DistantTone(b.x,b.z,map),DistantTone(c.x,c.z,map));
                    cell.Triangle(a,c,d,DistantTone(a.x,a.z,map),DistantTone(c.x,c.z,map),DistantTone(d.x,d.z,map));
                }
                GroundCell(parent,"Distant landscape-"+ix+"-"+iz,cell,soil);
            }
        }

        private sealed class NaturalRockCatalog
        {
            private const string Folder=Imported+"ports/unity/Art/Map/Rocks/";
            private readonly Dictionary<string,(Mesh mesh,Matrix4x4 local)> catalog=new();
            public readonly Material Moss;
            public readonly Material Cliff;
            public NaturalRockCatalog() { Moss=Surface("moss_rock");Cliff=Surface("cliff"); }
            private static Material Surface(string name)
            {
                var shader=Require<Shader>("Assets/Rubezh/Art/NaturalRockSurface.shader");
                var path=Generated+"/NaturalRock-"+name+".mat";
                var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(mat==null){mat=new Material(shader);AssetDatabase.CreateAsset(mat,path);}else mat.shader=shader;
                mat.SetTexture("_MainTex",RequirePbrTexture(Folder+name+"_albedo.png",false,true));
                mat.SetTexture("_NormalMap",RequirePbrTexture(Folder+name+"_normal.png",true,false,512));
                mat.SetTexture("_ORM",RequirePbrTexture(Folder+name+"_orm.png",false,false,512));
                mat.enableInstancing=true;EditorUtility.SetDirty(mat);return mat;
            }
            public CombineInstance Part(string name,Vector3 position,float rotation,Vector3 scale)
            {
                if(!catalog.TryGetValue(name,out var src))
                {
                    string path=Folder+name+".glb";
                    if(AssetDatabase.LoadAssetAtPath<GameObject>(path)==null)AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                    var prefab=Require<GameObject>(path);
                    var filters=prefab.GetComponentsInChildren<MeshFilter>(true);
                    if(filters.Length!=1||filters[0].sharedMesh==null)throw new BuildFailedException("Invalid natural rock "+name);
                    var f=filters[0];src=(f.sharedMesh,prefab.transform.worldToLocalMatrix*f.transform.localToWorldMatrix);
                    if(src.mesh.subMeshCount!=1)throw new BuildFailedException("Rock must use one surface "+name);
                    foreach(var raw in src.mesh.vertices)
                    {
                        var v=src.local.MultiplyPoint3x4(raw);
                        if(new Vector2(v.x,v.z).magnitude>1.025f||v.y<-.025f||v.y>1.7f)
                            throw new BuildFailedException("Rock mesh normalization changed "+name);
                    }
                    catalog.Add(name,src);
                }
                return new CombineInstance{mesh=src.mesh,transform=Matrix4x4.TRS(position,Quaternion.Euler(0,rotation,0),scale)*src.local};
            }
        }
        private static string MossRock(int i)=>"arena_moss_rock_"+(i%6+1).ToString("D2");
        private static void NaturalRockBatch(GameObject parent,string name,List<CombineInstance> parts,Material material,bool cast,Func<Vector3,bool> allowed)
        {
            if(parts.Count==0)return;
            int vertices=0;
            foreach(var part in parts)
            {
                vertices+=part.mesh.vertexCount;
                foreach(var raw in part.mesh.vertices)
                    if(!allowed(part.transform.MultiplyPoint3x4(raw)))throw new BuildFailedException("Rock art violates layout: "+name);
            }
            if(vertices>60000)throw new BuildFailedException("Natural rock batch exceeds mobile vertex budget "+name);
            var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt16};
            mesh.CombineMeshes(parts.ToArray(),true,true,false);mesh.RecalculateBounds();
            if(mesh.subMeshCount!=1||mesh.vertexCount==0)throw new BuildFailedException("Empty natural rock batch "+name);
            var path=Generated+"/Natural-"+name+".asset";
            var saved=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(saved==null)AssetDatabase.CreateAsset(mesh,path);
            else{EditorUtility.CopySerialized(mesh,saved);UnityEngine.Object.DestroyImmediate(mesh);mesh=saved;}
            var go=new GameObject(name);go.transform.SetParent(parent.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;
            renderer.shadowCastingMode=cast?ShadowCastingMode.On:ShadowCastingMode.Off;renderer.receiveShadows=true;
        }
        private static void CreateNaturalIslandRocks(GameObject root,NaturalRockCatalog catalog,int index,Vector3 center,float radius)
        {
            int pair=index/2;float yaw=pair*49f+(index%2)*180f;
            var list=new List<CombineInstance>();
            list.Add(catalog.Part(MossRock(pair),center+Vector3.up*.09f,yaw,new Vector3(radius*.90f,radius*.82f,radius*.90f)));
            for(int j=0;j<2;j++)
            {
                float angle=(yaw+95f+j*166f)*Mathf.Deg2Rad;
                var at=center+new Vector3(Mathf.Cos(angle)*radius*.48f,.12f,Mathf.Sin(angle)*radius*.48f);
                list.Add(catalog.Part(MossRock(pair+j+3),at,yaw+37*j,new Vector3(radius*.40f,radius*.43f,radius*.40f)));
            }
            NaturalRockBatch(root,"Matched rocky island-"+index,list,catalog.Moss,true,p=>new Vector2(p.x-center.x,p.z-center.z).magnitude<=radius+.001f);
        }
        private static void CreateExteriorRockwork(GameObject root,SkirmishView.Map map,NaturalRockCatalog catalog)
        {
            // Low background ridges, not additional obstacles. All vertices
            // are checked against the playable rectangle before mesh creation.
            for(int side=0;side<4;side++)
            {
                bool alongZ=side<2;float sign=side%2==0?-1f:1f;
                float along=alongZ?map.half_length:map.half_width;
                float across=alongZ?map.half_width:map.half_length;
                var cliffs=new List<CombineInstance>();var boulders=new List<CombineInstance>();
                Vector3 At(float t,float depth,float sink)
                {
                    float v=t*along;float outwards=sign*(across+depth);
                    float x=alongZ?outwards:v,z=alongZ?v:outwards;
                    float h=depth>7f?DistantElevation(x,z,map):GroundElevation(x,z,map);
                    return new Vector3(x,h-sink,z);
                }
                float facing=alongZ?(sign>0?-90f:90f):(sign>0?180f:0f);
                for(int i=0;i<4;i++)
                {
                    float t=-.78f+i*.53f+.055f*Mathf.Cos(i*2.7f+side);
                    float depth=9.6f+.9f*Mathf.Sin(i*2.1f+side);
                    float scale=2.6f+.35f*Mathf.Cos(i*1.2f+side);
                    cliffs.Add(catalog.Part("arena_cliff_01",At(t,depth,.46f),facing+18f*Mathf.Sin(i*2.1f),new Vector3(scale,1.42f+.18f*i,scale*.79f)));
                }
                for(int i=0;i<9;i++)
                {
                    float t=-.91f+i*.23f+.045f*Mathf.Sin(i*1.8f+side);
                    float depth=5.9f+.65f*Mathf.Cos(i*1.9f+side);
                    float scale=.82f+.36f*(.5f+.5f*Mathf.Cos(i*2.9f));
                    boulders.Add(catalog.Part(MossRock(i+side),At(t,depth,.16f),57f*i+facing,new Vector3(scale,scale*.85f,scale)));
                }
                bool Outside(Vector3 p)=>Mathf.Abs(p.x)>map.half_width+.02f||Mathf.Abs(p.z)>map.half_length+.02f;
                NaturalRockBatch(root,"Exterior cliff-"+side,cliffs,catalog.Cliff,false,Outside);
                NaturalRockBatch(root,"Exterior moss rocks-"+side,boulders,catalog.Moss,false,Outside);
            }
            Debug.Log("NATURAL_ROCK_ART_OK: 16 exterior cliffs, 36 moss rocks, 8 collision-matched islands; render-only");
        }
    }
}
