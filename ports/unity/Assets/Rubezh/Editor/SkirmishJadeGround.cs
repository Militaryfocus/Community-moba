using System.IO;
using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using Kind=Rubezh.EditorTools.JadeCartography.Kind;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Texture and mesh are immutable Android build assets. No source
        // swatches, per-fragment path search or paint pass at runtime.
        private static void BuildJadeGround(GameObject root,SkirmishView.Map map,ThreeTrails navigation,
            Vector2 spirit,Vector2 guardian)
        {
            const string sourcePath="Assets/Rubezh/Art/JadeWeave.png";
            var sample=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
            if(!ImageConversion.LoadImage(sample,File.ReadAllBytes(sourcePath),false) ||
                sample.width!=sample.height)throw new BuildFailedException("Jade Rift swatches are incomplete");
            var colors=sample.GetPixels32();
            var data=new byte[colors.Length*4];
            for(int i=0;i<colors.Length;i++)
            {
                var c=colors[i];data[4*i]=c.r;data[4*i+1]=c.g;data[4*i+2]=c.b;data[4*i+3]=255;
            }
            var canvas=new JadeCartography(data,sample.width);
            Object.DestroyImmediate(sample);
            for(int i=0;i<navigation.trails.Length;i++)
            {
                var t=navigation.trails[i];
                for(int j=1;j<t.points.Length;j++)
                {
                    var a=t.points[j-1];var b=t.points[j];
                    canvas.Segment(a.x,a.y,b.x,b.y,t.width,i<map.routes.Length);
                }
            }
            foreach(var b in map.obstacles)canvas.Place(Kind.Bed,b.pos[0],b.pos[1],b.radius);
            foreach(var b in map.stones)canvas.Place(Kind.Bed,b.pos[0],b.pos[1],b.radius);
            foreach(var b in map.towers)canvas.Place(Kind.Post,b.pos[0],b.pos[1],b.radius);
            foreach(var b in map.brushes)canvas.Place(Kind.Brush,b.pos[0],b.pos[1],Mathf.Max(b.radii[0],b.radii[1]));
            foreach(var camp in map.side_camps.sites)
            {
                bool buff=camp.reward=="purple"||camp.reward=="orange";
                canvas.Place(Kind.Clearing,camp.center[0],camp.center[1],buff?2.75f:1.75f);
            }
            for(int team=0;team<2;team++)
            {
                var c=map.Core(team);
                canvas.Place(Kind.Well,c.X,c.Y,map.fountain_radius+.7f);
            }
            canvas.Place(Kind.Spring,spirit.x,spirit.y,3.72f);
            canvas.Place(Kind.Grotto,guardian.x,guardian.y,4.09f);

            const int extent=3072;
            var baked=new Texture2D(extent,extent,TextureFormat.RGBA32,false,true);
            baked.LoadRawTextureData(canvas.Bake(extent));
            baked.Apply(false,false);
            var path=Generated+"/JadeRift.png";
            File.WriteAllBytes(path,ImageConversion.EncodeToPNG(baked));
            Object.DestroyImmediate(baked);
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType=TextureImporterType.Default;
            importer.npotScale=TextureImporterNPOTScale.None;
            importer.sRGBTexture=true;
            importer.alphaSource=TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency=false;
            importer.isReadable=false;
            importer.mipmapEnabled=true;
            importer.wrapMode=TextureWrapMode.Clamp;
            importer.filterMode=FilterMode.Bilinear;
            importer.maxTextureSize=4096;
            var android=importer.GetPlatformTextureSettings("Android");
            android.overridden=true;
            android.maxTextureSize=4096;
            android.format=TextureImporterFormat.ASTC_6x6;
            importer.SetPlatformTextureSettings(android);
            importer.SaveAndReimport();
            var surface=JadeMaterial("JadeGround");
            surface.mainTexture=Require<Texture2D>(path);
            if(surface.mainTexture.width!=extent)throw new BuildFailedException("Terrain texture was resized");
            EditorUtility.SetDirty(surface);

            // The central 64 metres have half-metre vertex spacing. Outside
            // the rock rim a lower mesh fades into the distant landscape.
            for(int iz=-3;iz<3;iz++)
            for(int ix=-3;ix<3;ix++)
            {
                var m=new LandscapeMesh();
                bool far=ix< -2||ix>1||iz< -2||iz>1;
                const int n=32;
                Vector3 At(int x,int z)
                {
                    float X=(ix+x/(float)n)*16,Z=(iz+z/(float)n)*16;
                    float Edge(float a)=>a+Mathf.Sign(a)*Mathf.Max(0,Mathf.Abs(a)-32f);
                    X=Edge(X);Z=Edge(Z);
                    float outside=Mathf.Max(0,Mathf.Max(Mathf.Abs(X),Mathf.Abs(Z))-26.55f);
                    float y=-.055f-Mathf.Min(4.4f,outside*.34f);
                    return new Vector3(X,y,Z);
                }
                void Add(Vector3 a,Vector3 b,Vector3 c)
                {
                    m.Triangle(a,b,c,Color.white,Color.white,Color.white);
                    for(int k=m.Points.Count-3;k<m.Points.Count;k++)
                    {
                        var v=m.Points[k];
                        float d=Mathf.Max(Mathf.Abs(v.x),Mathf.Abs(v.z));
                        float t=Mathf.Clamp01((d-27)/9f);
                        var uv=new Vector2(v.x,v.z)/(2*JadeCartography.Reach)+Vector2.one*.5f;
                        m.UV[k]=new Vector2(Mathf.PingPong(uv.x,1f),Mathf.PingPong(uv.y,1f));
                        m.Colors[k]=Color.Lerp(Color.white,new Color(.25f,.51f,.75f),t);
                    }
                }
                int step=far?4:1;
                for(int x=0;x<n;x+=step)
                for(int z=0;z<n;z+=step)
                {
                    var a=At(x,z);var b=At(x,z+step);
                    var c=At(x+step,z+step);var d=At(x+step,z);
                    Add(a,b,c);Add(c,d,a);
                }
                PersistLandscapeCell(root,"Jade-Ground-"+(ix+3)+"-"+(iz+3),m,surface,false);
            }
        }
    }
}
