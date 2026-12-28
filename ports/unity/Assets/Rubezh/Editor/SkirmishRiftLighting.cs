using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using Rubezh.Preview;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private static void BakeRiftLight(GameObject root,SkirmishView view)
        {
            var volume=new RiftOcclusion();
            int cells=0;
            foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var label=filter.gameObject.name;
                bool Static(string prefix)=>label.StartsWith(prefix,System.StringComparison.Ordinal);
                if(!Static("Jade-Walls-") && !Static("Jade-Rim-") && !Static("Jade-Gate-"))continue;
                var mesh=filter.sharedMesh;
                var xyz=mesh.vertices;
                var index=mesh.triangles;
                var matrix=filter.transform.localToWorldMatrix;
                var cast=new RiftOcclusion.Point[xyz.Length];
                for(int i=0;i<xyz.Length;i++)
                {
                    var p=matrix.MultiplyPoint3x4(xyz[i]);
                    cast[i]=new RiftOcclusion.Point(p.x,p.y,p.z);
                }
                for(int i=0;i<index.Length;i+=3)
                    volume.Triangle(cast[index[i]],cast[index[i+1]],cast[index[i+2]]);
                cells++;
            }
            if(cells==0)throw new BuildFailedException("No static casters for the forest light field.");
            var field=volume.Bake();
            // The fourth channel is independent data. No transparency dilation,
            // premultiplication or sRGB conversion during compression.
            const int size=RiftOcclusion.Side;
            var tex=new Texture2D(size,size,TextureFormat.RGBA32,false,true)
            {
                name="RiftCanopy",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
            };
            tex.LoadRawTextureData(field);
            tex.Apply(false,false);
            EditorUtility.CompressTexture(tex,TextureFormat.ASTC_4x4,TextureCompressionQuality.Normal);
            if(tex.format!=TextureFormat.ASTC_4x4)
                throw new BuildFailedException("Packed light volume requires ASTC.");
            tex.Apply(false,true);
            string path=Generated+"/RiftCanopy.asset";
            var saved=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(saved==null)AssetDatabase.CreateAsset(tex,path);
            else
            {
                EditorUtility.CopySerialized(tex,saved);
                Object.DestroyImmediate(tex);
                EditorUtility.SetDirty(saved);
            }
            view.riftCanopy=Require<Texture2D>(path);
            if(view.riftCanopy.width!=size || view.riftCanopy.height!=size ||
                view.riftCanopy.mipmapCount!=1 || view.riftCanopy.isReadable ||
                view.riftCanopy.format!=TextureFormat.ASTC_4x4 || view.riftCanopy.wrapMode!=TextureWrapMode.Clamp)
                throw new BuildFailedException("Invalid baked canopy data.");

            // Back-to-front horizontal slices follow the light ray. Depth
            // testing against opaque actors cuts off the layers below them.
            // Vertex weights go to zero at every skipped tile boundary.
            var meshData=new LandscapeMesh();
            const int grid=RiftOcclusion.Grid, stride=grid+1;
            var weight=RiftOcclusion.Margins(field);
            for(int layer=0;layer<4;layer++)
            {
                float y=.29f+.60f*layer;
                Vector3 At(int x,int z)=>new Vector3((x/(float)grid-.5f)*RiftOcclusion.Span+
                    (y-RiftOcclusion.Floor)*RiftOcclusion.SlopeX,y,(z/(float)grid-.5f)*RiftOcclusion.Span+
                    (y-RiftOcclusion.Floor)*RiftOcclusion.SlopeZ);
                Color Dye(int i)=>new Color(weight[i],layer/3f,0f,1f);
                for(int z=0;z<grid;z++)
                for(int x=0;x<grid;x++)
                {
                    int a=z*stride+x,b=a+stride,c=b+1,d=a+1;
                    if(weight[a]+weight[b]+weight[c]+weight[d]<=0)continue;
                    var p=At(x,z);var q=At(x,z+1);var r=At(x+1,z+1);var s=At(x+1,z);
                    meshData.Triangle(p,q,r,Dye(a),Dye(b),Dye(c));
                    meshData.Triangle(p,r,s,Dye(a),Dye(c),Dye(d));
                }
            }
            if(meshData.Points.Count==0 || meshData.Points.Count>60000)
                throw new BuildFailedException("Invalid volume vertex budget "+meshData.Points.Count);
            PersistLandscapeCell(root,"RiftShafts",meshData,JadeMaterial("RiftShafts"),false);
            view.riftShafts=root.transform.Find("RiftShafts").GetComponent<Renderer>();
            view.riftShafts.receiveShadows=false;
            view.riftShafts.enabled=false;
        }

    }
}
