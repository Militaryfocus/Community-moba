using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Each weave uses a different periodic motif. Bake the highlights and
        // enamel once. The mobile shader needs only a single additional sample.
        private static Color Inlay(string id)
        {
            int hex=id switch
            {
                "granit"=>0x34f8ce, "asteria"=>0xada0ff, "mgla"=>0xff7c55,
                "iskra"=>0xcf77ff, "ratibor"=>0xffba57, "strizh"=>0x4effad,
                "omela"=>0xff649d, "gorn"=>0xff7029, "lada"=>0x83fffb,
                "tikhon"=>0xffef99, "veya"=>0x89d7ff, "klin"=>0xff265a,
                _=>throw new BuildFailedException("No costume ink for "+id)
            };
            return new Color32((byte)(hex>>16),(byte)(hex>>8),(byte)hex,255);
        }

        private static float Weave(string id,float x,float y)
        {
            float a=x*2*Mathf.PI,b=y*2*Mathf.PI;
            float wave=Mathf.Sin(b+1.5f*Mathf.Cos(a));
            float leaf=Mathf.Abs(Mathf.Cos(a))+.7f*Mathf.Cos(b);
            float tooth=2*Mathf.Abs(2*x-1)-1;
            return id switch
            {
                "granit"=>Mathf.Cos(2*b+2*tooth)+.2f*Mathf.Cos(3*a),
                "asteria"=>Mathf.Cos(a)+Mathf.Cos(b)-.4f,
                "mgla"=>wave-.4f*Mathf.Sin(3*a),
                "iskra"=>Mathf.Sin(2*a+Mathf.Abs(2*b-2*Mathf.PI)+Mathf.Sin(4*b)),
                "ratibor"=>Mathf.Abs(Mathf.Cos(a))+Mathf.Abs(Mathf.Sin(b))-1.3f,
                "strizh"=>leaf-.3f*Mathf.Sin(a+b),
                "omela"=>Mathf.Sin(a+2*wave)+.5f*Mathf.Cos(3*b),
                "gorn"=>Mathf.Cos(a+Mathf.Sin(3*b))+Mathf.Sin(2*b+Mathf.Cos(5*a)),
                "lada"=>Mathf.Sin(3*a+wave)+.5f*Mathf.Cos(b),
                "tikhon"=>Mathf.Cos(3*a)*Mathf.Cos(3*b)-.2f,
                "veya"=>Mathf.Sin(b+3*tooth+Mathf.Sin(2*a)),
                "klin"=>Mathf.Sin(3*a+b)+Mathf.Cos(a+2*b),
                _=>0
            };
        }

        private static Material SewFabric(Material original,Mesh garment,string id)
        {
            // Bind-space projection follows deformation, even for weapons.
            var vertices=garment.vertices;
            var uv=new Vector2[vertices.Length];
            for(int i=0;i<uv.Length;i++)
            {
                Vector3 p=vertices[i];
                uv[i]=new Vector2(3.55f*p.x+1.17f*p.z,3.55f*p.y-2.34f*p.z);
            }
            garment.uv=uv;
            const int size=128;
            string name="Inlay-"+id;
            var texture=new Texture2D(size,size,TextureFormat.RGBA32,true,true)
            {name=name,wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear};
            var ink=Inlay(id);
            var pixel=new Color32[size*size];
            for(int y=0;y<size;y++)
            for(int x=0;x<size;x++)
            {
                float stroke=Mathf.Abs(Weave(id,(x+.5f)/size,(y+.5f)/size));
                float line=Mathf.Clamp01(1.05f-4.9f*stroke);
                float yarn=((x+y)%4)*.016f;
                float value=.59f+yarn+.18f*line-.16f*Mathf.Clamp01(1f-6f*Mathf.Abs(.26f-stroke));
                pixel[y*size+x]=new Color(value+.18f*line*ink.r,value+.18f*line*ink.g,value+.18f*line*ink.b,line);
            }
            texture.SetPixels32(pixel);
            texture.Apply(true,true);
            AssetDatabase.CreateAsset(texture,Generated+"/"+name+".asset");
            var fabric=new Material(original){name=name};
            if(!fabric.HasProperty("_CostumeTex"))throw new BuildFailedException("Expected Vanguard costume shader");
            fabric.SetTexture("_CostumeTex",texture);
            fabric.SetColor("_CostumeInk",ink);
            fabric.EnableKeyword("RUBEZH_MASTERWORK");
            string path=Generated+"/"+name+".mat";
            AssetDatabase.CreateAsset(fabric,path);
            return Require<Material>(path);
        }

        // Separate 5:4 portraits. Preserve the painted face from the HD source,
        // relight the costume, add the matching engraved shoulder panels and
        // a different constellation for each masterwork.
        private static Texture2D PortraitOfLegend(Texture2D painting,string id)
        {
            const int w=320,h=256;
            int icon=SkirmishView.CostumeCell(id);
            if(icon<0)throw new BuildFailedException("Missing HD portrait for "+id);
            Color glow=Inlay(id);
            Color shade=id switch
            {
                "granit"=>new Color(.44f,.24f,.11f), "asteria"=>new Color(.17f,.11f,.41f),
                "mgla"=>new Color(.26f,.23f,.25f), "iskra"=>new Color(.35f,.13f,.61f),
                "ratibor"=>new Color(.55f,.048f,.09f), "strizh"=>new Color(.025f,.43f,.27f),
                "omela"=>new Color(.19f,.32f,.11f), "gorn"=>new Color(.18f,.12f,.15f),
                "lada"=>new Color(.74f,.85f,.93f), "tikhon"=>new Color(.79f,.65f,.38f),
                "veya"=>new Color(.34f,.48f,.78f), _=>new Color(.19f,.035f,.09f)
            };
            var target=new Texture2D(w,h,TextureFormat.RGBA32,true);
            var pixels=new Color32[w*h];
            for(int y=0;y<h;y++)
            for(int x=0;x<w;x++)
            {
                float u=(x+.5f)/w,v=(y+.5f)/h;
                Color source=painting.GetPixelBilinear((icon%4+.015f+.97f*u)/4f,(2-icon/4+.015f+.97f*v)/3f);
                float dx=(u-.5f)*1.25f,dy=v-.56f,r=Mathf.Sqrt(dx*dx+dy*dy);
                float frame=Mathf.SmoothStep(0f,1f,(r-.19f)*5f);
                float brightness=source.grayscale;
                Color cloth=Color.Lerp(shade*2.15f,glow,brightness*brightness)*brightness;
                Color lit=Color.Lerp(source,cloth,.12f+.63f*frame);
                float ring=Mathf.Abs(r-.46f);
                float star=Mathf.Pow(Mathf.Abs(Mathf.Cos((icon+7)*Mathf.Atan2(dx,dy))),36f);
                float radius=Mathf.Abs(dx);
                float shoulder=Mathf.Abs(v-.22f-.56f*(radius-.38f));
                float carving=Mathf.Abs(Weave(id,Mathf.Repeat(radius*6,1),Mathf.Repeat(v*4,1)));
                float trim=Mathf.Max(Mathf.Clamp01(1-shoulder*122),
                    .4f*Mathf.Clamp01(1-carving*5)*Mathf.Clamp01(1-shoulder*17));
                float halo=.33f*Mathf.Clamp01(1-ring*126)+(.37f*star+.08f)*Mathf.Clamp01(1-ring*13);
                lit+=glow*frame*(halo+trim+.08f*star*brightness);
                lit.a=1;
                pixels[y*w+x]=lit;
            }
            target.SetPixels32(pixels);
            return SavePainting(target,"MasterPortrait-"+id);
        }
    }
}
