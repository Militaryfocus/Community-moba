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
        // Reuse the compressed coverage mask. Actors, fish and splash
        // geometry never need a readable copy or a second river definition.
        private static void ConfigureWildlife(SkirmishView view,Vector2 spirit,Vector2 guardian)
        {
            view.jadePools=new Vector4(spirit.x,spirit.y,guardian.x,guardian.y);
            var ground=JadeMaterial("JadeGround");
            ground.SetVector("_JadePools",view.jadePools);
            EditorUtility.SetDirty(ground);
            view.jadeFauna=JadeMaterial("JadeFauna");
            view.jadeFauna.mainTexture=ground.mainTexture;
            EditorUtility.SetDirty(view.jadeFauna);
        }

        // Save both layers as immutable assets. Their sampling contracts
        // differ: clamped sRGB albedo versus periodic linear relief data.
        private static Texture2D SaveJadeSurface(string name,byte[] pixels,int extent,int levels,bool detail)
        {
            var wrap=detail?TextureWrapMode.Repeat:TextureWrapMode.Clamp;
            var baked=new Texture2D(extent,extent,TextureFormat.RGBA32,true,detail)
            {
                name=name, wrapMode=wrap, filterMode=FilterMode.Trilinear
            };
            baked.SetPixelData(pixels,0);
            baked.Apply(true,false);
            EditorUtility.CompressTexture(baked,TextureFormat.ASTC_6x6,TextureCompressionQuality.Normal);
            if(baked.format!=TextureFormat.ASTC_6x6 || baked.mipmapCount!=levels)
                throw new BuildFailedException("Incomplete compressed surface "+name);
            baked.Apply(false,true);
            var path=Generated+"/"+name+".asset";
            var existing=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(existing==null)AssetDatabase.CreateAsset(baked,path);
            else
            {
                EditorUtility.CopySerialized(baked,existing);
                Object.DestroyImmediate(baked);
                EditorUtility.SetDirty(existing);
            }
            var saved=Require<Texture2D>(path);
            if(saved.width!=extent || saved.height!=extent || saved.mipmapCount!=levels ||
                saved.format!=TextureFormat.ASTC_6x6 || saved.isReadable || saved.wrapMode!=wrap)
                throw new BuildFailedException("Incorrect baked texture storage "+name);
            return saved;
        }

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
            float half=Mathf.Max(map.half_width,map.half_length);
            var canvas=new JadeCartography(data,sample.width,half);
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
            foreach(var b in map.brushes)canvas.Place(Kind.Brush,b.pos[0],b.pos[1],b.radii[0],b.radii[1]);
            foreach(var camp in map.side_camps.sites)
                canvas.PlaceCamp(camp.reward,camp.center[0],camp.center[1]);
            for(int team=0;team<2;team++)
            {
                var c=map.Core(team);
                canvas.Place(Kind.Well,c.X,c.Y,map.fountain_radius+.7f);
            }
            canvas.Place(Kind.Spring,spirit.x,spirit.y,4.50f);
            canvas.Place(Kind.Grotto,guardian.x,guardian.y,4.90f);

            // Built after the static props. A fallen tower and a dead monster
            // must never leave the outline of their former silhouette behind.
            foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var label=filter.gameObject.name;
                bool Has(string prefix)=>label.StartsWith(prefix,System.StringComparison.Ordinal);
                float opacity=Has("Jade-Walls-")||Has("Jade-Rim-")||Has("Jade-Gate-") ? .235f :
                    Has("Jade-Reeds-") ? .16f : Has("Jade-Fringe-") ? .24f :
                    Has("Jade-Lotus-Stair")||Has("Jade-Tidal-Stair") ? .19f : 0;
                if(opacity<=0)continue;
                var mesh=filter.sharedMesh;
                var vertices=mesh.vertices;
                var matrix=filter.transform.localToWorldMatrix;
                var cast=new JadeCartography.Caster[vertices.Length];
                for(int j=0;j<vertices.Length;j++)
                {
                    var q=matrix.MultiplyPoint3x4(vertices[j]);
                    cast[j]=new JadeCartography.Caster(q.x,q.y,q.z);
                }
                canvas.Cast(cast,mesh.triangles,opacity);
            }

            const int extent=3072;
            // Generate the complete mip chain in colour space, then compress
            // explicitly. An Android importer override alone left a 48 MiB
            // RGBA32 texture in the first QA player. Keep alpha as water data.
            var surface=JadeMaterial("JadeGround");
            surface.mainTexture=SaveJadeSurface("JadeRift",canvas.Bake(extent),extent,12,false);
            var detail=SaveJadeSurface("JadeRelief",JadeCartography.BakeDetail(),
                JadeCartography.DetailSize,10,true);
            surface.SetTexture("_JadeDetail",detail);
            EditorUtility.SetDirty(surface);

            // The central four by four patches cover the whole field. Start
            // the falloff at a vertex outside the play limit, so interpolating
            // across a triangle cannot pull a hero's feet above the surface.
            const int n=32;
            const float span=JadeCartography.Reach*.5f;
            float rim=Mathf.Ceil((half+.20f)*n/span)*span/n;
            // Reflect only the forest strip around the outside. A full
            // texture repeat would put ghost lanes beyond the cliff edge.
            float GroundUV(float a)
            {
                float d=Mathf.Abs(a);
                if(d>JadeCartography.Reach)
                    d=JadeCartography.Reach-Mathf.PingPong((d-JadeCartography.Reach)*.43f,
                        JadeCartography.Reach-half-1.6f);
                return .5f+Mathf.Sign(a)*d/(2*JadeCartography.Reach);
            }
            for(int iz=-3;iz<3;iz++)
            for(int ix=-3;ix<3;ix++)
            {
                var m=new LandscapeMesh();
                bool far=ix< -2||ix>1||iz< -2||iz>1;
                Vector3 At(int x,int z)
                {
                    float X=(ix+x/(float)n)*span,Z=(iz+z/(float)n)*span;
                    float Edge(float a)=>a+Mathf.Sign(a)*Mathf.Max(0,Mathf.Abs(a)-JadeCartography.Reach);
                    X=Edge(X);Z=Edge(Z);
                    float outside=Mathf.Max(0,Mathf.Max(Mathf.Abs(X),Mathf.Abs(Z))-rim);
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
                        float t=Mathf.Clamp01((d-rim)/9f);
                        m.UV[k]=new Vector2(GroundUV(v.x),GroundUV(v.z));
                        // Alpha is surface finish. Water and team visibility
                        // remain independent per-pixel masks.
                        var tint=Color.Lerp(Color.white,new Color(.25f,.51f,.75f),t);
                        tint.a=canvas.MineralMask(v.x,v.z);
                        m.Colors[k]=tint;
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
