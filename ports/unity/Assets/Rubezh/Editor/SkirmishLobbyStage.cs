using System.IO;
using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Bake source paintings at build time. Neither a PNG decoder nor readable
        // source bitmaps are required during gameplay.
        private static Texture2D ReadPainting(string name)
        {
            string path = Path.Combine(Application.dataPath, "..", "Art", "Presentation", name + ".png");
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(File.ReadAllBytes(path)) || texture.width < 1024 || texture.height < 720)
                throw new BuildFailedException("Invalid artwork: " + name);
            texture.name = name;
            return texture;
        }

        private static Texture2D SavePainting(Texture2D texture, string name)
        {
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.name = name;
            // Do not recompute the compressed mips. Compress offline, then
            // discard the CPU copy. Never compress small procedural UI masks.
            if (name.StartsWith("ArenaSigils", System.StringComparison.Ordinal) ||
                name == "ArenaHeroPortraits" || name == "ArenaLaurels" || name == "ArenaModes" ||
                name == "VanguardArrival" || name == "ArenaSky" || name.EndsWith("Court", System.StringComparison.Ordinal))
            {
                texture.Apply(texture.mipmapCount > 1, false);
                EditorUtility.CompressTexture(texture, TextureFormat.ASTC_4x4, TextureCompressionQuality.Normal);
                if (texture.format != TextureFormat.ASTC_4x4)
                    throw new BuildFailedException("Expected ASTC art for " + name);
                texture.Apply(false, true);
            }
            else texture.Apply(texture.mipmapCount > 1, true);
            string path = Generated + "/" + name + ".asset";
            AssetDatabase.CreateAsset(texture, path);
            return Require<Texture2D>(path);
        }

        // Keep the grid convention consistent with ArenaPresentation.SkillIcon.
        // Give each cell transparent gutters and a soft circular edge.
        private static Texture2D BakeSigils(string name)
        {
            var source = ReadPainting(name);
            if (source.width != source.height) throw new BuildFailedException("Expected square ability atlas");
            const int cell = 192, width = 4 * cell;
            var result = new Texture2D(width, width, TextureFormat.RGBA32, true);
            var pixels = new Color32[width * width];
            for (int y = 0; y < width; ++y)
            for (int x = 0; x < width; ++x)
            {
                float u = ((x % cell) + .5f) / cell - .5f;
                float v = ((y % cell) + .5f) / cell - .5f;
                float r = Mathf.Sqrt(u * u + v * v);
                Color color = source.GetPixelBilinear((x / cell + .5f + u * .952f) / 4,
                                                       (y / cell + .5f + v * .952f) / 4);
                color.a = Mathf.Clamp01((.49f - r) * cell);
                pixels[y * width + x] = color;
            }
            Object.DestroyImmediate(source);
            result.SetPixels32(pixels);
            return SavePainting(result, "Arena" + name);
        }

        // Source paintings may have dimensions that are not multiples of
        // the grid. Sample inside each nominal cell so neighbours cannot bleed.
        private static Texture2D BakePaintedPortraits()
        {
            var source = ReadPainting("HeroPortraitsHD");
            if (source.width < 1280 || source.height < 768 ||
                Mathf.Abs(source.width/(float)source.height - 5f/3f) > .04f)
                throw new BuildFailedException("Expected a 4 by 3 portrait painting with 5:4 cells");
            const int w=320, h=256, width=w*4, height=h*3;
            var target = new Texture2D(width,height,TextureFormat.RGBA32,false);
            var pixels = new Color32[width*height];
            for (int y=0;y<height;y++)
            for (int x=0;x<width;x++)
            {
                float u=(x/w+.015f+.97f*((x%w+.5f)/w))/4;
                float v=(y/h+.015f+.97f*((y%h+.5f)/h))/3;
                pixels[y*width+x]=source.GetPixelBilinear(u,v);
            }
            Object.DestroyImmediate(source);
            target.SetPixels32(pixels);
            return SavePainting(target,"ArenaHeroPortraits");
        }

        // Keep the entire HD painting. Only trim incomplete 4x4 blocks at the edge.
        private static Texture2D BakeVista(string sourceName, string targetName)
        {
            var source = ReadPainting(sourceName);
            int w = source.width & ~3, h = source.height & ~3;
            if (w < 1280 || Mathf.Abs(w/(float)h - 16f/9f) > .015f)
                throw new BuildFailedException("Expected 16:9 panorama " + sourceName);
            var target = new Texture2D(w,h,TextureFormat.RGBA32,false);
            var pixels = source.GetPixels32();
            var trimmed = new Color32[w*h];
            for(int y=0;y<h;y++) System.Array.Copy(pixels,y*source.width,trimmed,y*w,w);
            target.SetPixels32(trimmed);
            Object.DestroyImmediate(source);
            return SavePainting(target,targetName);
        }

        // Two rows from the top. Keep all four illustrations in a single
        // texture, with independent gutters and no bitmap decoding in play.
        private static Texture2D BakeVignettes(bool medals)
        {
            var source=ReadPainting(medals?"Laurels":"Modes");
            if(Mathf.Abs(source.width/(float)source.height-(medals?1f:16f/9f))>.015f)
                throw new BuildFailedException("Unexpected vignette grid " + source.name);
            int w=medals?384:432, h=medals?384:288;
            var target=new Texture2D(w*2,h*2,TextureFormat.RGBA32,true);
            var pixels=new Color32[4*w*h];
            for(int y=0;y<2*h;y++)
            for(int x=0;x<2*w;x++)
            {
                float u=(x%w+.5f)/w, v=(y%h+.5f)/h;
                // The four medallions were hand-composed off centre.
                float su=medals ? ((x/w==0?313f:938f)+(u-.5f)*570f)/1254f :
                    (x/w+.025f+.80f*u)*.5f;
                float sv=medals ? 1f-((y/h==0?916f:306f)+(.5f-v)*570f)/1254f :
                    (y/h+.018f+.964f*v)*.5f;
                Color ink=source.GetPixelBilinear(su,sv);
                float r=Mathf.Sqrt((u-.5f)*(u-.5f)+(v-.5f)*(v-.5f));
                ink.a=medals?Mathf.Clamp01((.497f-r)*42f):
                    Mathf.Clamp01(Mathf.Min(Mathf.Min(u,Mathf.Min(v,1-v))*32f,(1-u)*3.2f));
                pixels[y*2*w+x]=ink;
            }
            Object.DestroyImmediate(source);
            target.SetPixels32(pixels);
            return SavePainting(target,medals?"ArenaLaurels":"ArenaModes");
        }

        private static Material CourtMaterial(string name, Shader shader)
        {
            string path = Generated + "/" + name + ".mat";
            if (shader == null) throw new BuildFailedException("Missing material shader: " + name);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void BuildLobbyStage(SkirmishView view)
        {
            var root = new GameObject("Sky court");
            root.transform.position = new Vector3(200, 0, 200);
            view.lobbyStage = root;
            var signs = new Texture2D(320,320,TextureFormat.RGBA32,false);
            signs.LoadRawTextureData(HomeArtwork.BakeSigns());
            view.menuSigns = SavePainting(signs,"ArenaSigns");
            view.sigilSheetA = BakeSigils("SigilsA");
            view.sigilSheetB = BakeSigils("SigilsB");
            view.sigilSheetC = BakeSigils("SigilsC");
            view.sigilSheetD = BakeSigils("SigilsD");
            view.sigilSheetE = BakeSigils("SigilsE");
            view.heroPortraits = BakePaintedPortraits();
            var sky = BakeVista("Sky","ArenaSky");
            view.courtSkies = new[] { sky, BakeVista("MoonCourt","MoonCourt"),
                BakeVista("LotusCourt","LotusCourt"), BakeVista("ForgeCourt","ForgeCourt") };
            BakeVista("VanguardArrival","VanguardArrival");
            view.medallions = BakeVignettes(true);
            view.modeScenes = BakeVignettes(false);
            var panorama = CourtMaterial("SkyCourtPanorama", Require<Shader>("Assets/Rubezh/Art/LivingCourt.shader"));
            panorama.mainTexture = sky;
            var backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            backdrop.name = "Sunrise over the frontier";
            Object.DestroyImmediate(backdrop.GetComponent<Collider>());
            backdrop.transform.SetParent(root.transform, false);
            var renderer = backdrop.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = panorama;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            view.lobbyPanorama = backdrop.transform;
            view.panoramaAspect = sky.width / (float)sky.height;

            // Single shadow-receiving mesh. The raised inlaid star and the
            // alternating relief around the rim are real geometry.
            var court = CourtMaterial("SkyCourtMetal", Require<Shader>("Assets/Rubezh/Preview/SkyCourt.shader"));
            var baseMesh = new LandscapeMesh();
            Color night = new Color(.045f,.092f,.17f), blue = new Color(.105f,.205f,.29f);
            Color gold = new Color(1f,.76f,.39f), bronze = new Color(.48f,.25f,.105f);
            Color teal = new Color(.24f,.81f,.85f), ink = new Color(.025f,.052f,.106f);
            Lathe(baseMesh,Vector3.zero,
                new[]{-.98f,-.51f,-.44f,-.39f,-.28f,-.22f,-.17f,-.084f,-.06f,.015f,.08f,.112f,.13f},
                new[]{.23f,1.29f,1.33f,1.51f,1.54f,1.61f,1.61f,1.67f,1.67f,1.67f,1.64f,1.59f,1.56f},
                new[]{ink,night,bronze,gold,night,blue,teal,night,bronze,blue,gold,bronze,blue},96);
            Vector3 P(float radius, float angle, float level) =>
                Polar(Vector3.zero, radius, angle, level);
            void Band(float inner,float outer,Color a, Color b, int segments,float gap)
            {
                for(int i=0;i<segments;i++)
                {
                    float x=2f*Mathf.PI*(i+gap)/segments, y=2f*Mathf.PI*(i+1f-gap)/segments;
                    baseMesh.Quad(P(inner,x,.133f),P(inner,y,.133f),P(outer,y,.133f),P(outer,x,.133f),a,b);
                }
            }
            Band(1.471f,1.535f,bronze,gold,96,0);
            Band(1.425f,1.442f,teal,blue,48,.075f);
            Band(1.237f,1.257f,gold,bronze,96,0);
            Band(1.025f,1.039f,bronze,gold,96,0);
            Band(.83f,.851f,teal,blue,32,.12f);
            for(int i=0;i<32;i++)
            {
                float a=i*Mathf.PI/16f;
                var outer=P(1.407f,a,.134f);
                var inner=P(1.27f,a,.134f);
                var l=P(1.33f,a-.047f,.137f);
                var r=P(1.33f,a+.047f,.137f);
                baseMesh.Triangle(inner,outer,l,bronze,gold,bronze);
                baseMesh.Triangle(outer,inner,r,bronze,i%4==0?teal:blue,bronze);
                if(i%2!=0)continue;
                var tip=P(i%4==0?1.208f:.99f,a,.137f);
                var start=P(.22f,a,.137f);
                baseMesh.Triangle(start,tip,P(.68f,a-.129f,.137f),night,blue,gold);
                baseMesh.Triangle(tip,start,P(.68f,a+.129f,.137f),bronze,night,ink);
            }
            PersistLandscapeCell(root,"SkyCourt",baseMesh,court,false);
            BuildPavilion(root,view);
            Light Accent(string name,Vector3 position,Color color,float intensity)
            {
                var light=new GameObject(name).AddComponent<Light>();
                light.transform.SetParent(root.transform,false);
                light.transform.localPosition=position;
                light.type=LightType.Point; light.shadows=LightShadows.None;
                light.range=5.4f; light.color=color; light.intensity=intensity;
                return light;
            }
            view.courtRim=Accent("Sunlit rim",new Vector3(-1.3f,2.45f,1.1f),new Color(1f,.69f,.34f),3.1f);
            view.courtFill=Accent("Sky fill",new Vector3(1.6f,1.8f,-2.2f),new Color(.40f,.74f,1f),1.65f);
        }
    }
}
