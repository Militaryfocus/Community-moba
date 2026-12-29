using Rubezh.Preview;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private readonly struct Engraving
        {
            public readonly int Slot, Branches;
            public readonly float Offset, Cant;
            public readonly Color Stone, Edge;
            public Engraving(int slot,int cut,int edge,int rgb)
            {
                Slot=slot;
                Branches=4+cut%5;
                Offset=(cut*17+edge*11)*.113f;
                Cant=(edge%3-1)*.47f;
                Stone=new Color(((rgb>>16)&255)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f);
                Edge=slot==3?new Color(1f,.77f,.35f):Color.Lerp(Stone,Color.white,.42f);
            }

            // Hand-painted centres from the source masters. New facets are
            // drawn at atlas bake time, with the same dye as the cast itself.
            public Color Inlay(Color pigment,float x,float y,float r)
            {
                float glow=Mathf.Clamp01(.26f*pigment.r+.54f*pigment.g+.20f*pigment.b);
                float bevel=Mathf.Clamp01((r-.60f)*2.65f);
                float dark=1f-.43f*bevel-.18f*(1f-glow);
                float energy=glow*.19f*(.81f+.25f*y);
                var ink=new Color(
                    pigment.r*dark+energy*Stone.r,
                    pigment.g*dark+energy*Stone.g,
                    pigment.b*dark+energy*Stone.b);
                if(r<.61f)return ink;
                float angle=Mathf.Atan2(y,x);
                float arc=angle*Branches+Offset+Cant*bevel*2f;
                float stroke=.5f+.5f*Mathf.Cos(arc);
                float cut=.5f+.5f*Mathf.Cos(arc*2f+.25f);
                float reach=.89f-.070f*stroke;
                float wire=Mathf.Clamp01(1f-Mathf.Abs(r-reach)*55f);
                float vein=Mathf.Clamp01(1f-Mathf.Abs(r-.917f)*61f);
                float facet=Mathf.Clamp01((r-reach)*40f)*Mathf.Clamp01((.914f-r)*49f);
                float light=Mathf.Clamp01(.48f+.35f*y-.21f*x+.39f*cut);
                float star=Mathf.Clamp01(1f-Mathf.Abs(r-.823f)*10f-(1f-stroke)*27f);
                float arcLight=Mathf.Clamp01(.95f-(1f-cut)*3.47f);
                // Interrupt the cast border at the base to seat one to three
                // gemstones. The shape code also survives desaturation.
                float groove=1f-Mathf.Clamp01((-y-.79f)*22f)*Mathf.Clamp01((.19f+.057f*Slot-Mathf.Abs(x))*17f);
                ink=Color.Lerp(ink,new Color(.022f,.033f,.074f),Mathf.Clamp01((r-.89f)*17f)*.82f);
                ink=Color.Lerp(ink,Stone*(.42f+.66f*light),facet*.91f*groove);
                ink+=Edge*((.29f+.46f*light)*wire+.68f*star+.46f*vein*arcLight)*groove;
                float rim=Mathf.Clamp01(1f-Mathf.Abs(r-.954f)*64f);
                ink+=Edge*(rim*(.38f+.39f*light));
                if(y<-.69f)
                {
                    float d=100f;
                    for(int i=0;i<Slot;i++)
                    {
                        float px=(i-(Slot-1)*.5f)*.167f;
                        d=Mathf.Min(d,Mathf.Abs(px-x)+.86f*Mathf.Abs(y+.846f-.59f*px*px));
                    }
                    ink=Color.Lerp(ink,new Color(.018f,.033f,.055f),Mathf.Clamp01((.113f-d)*30f));
                    ink=Color.Lerp(ink,Edge*(1.2f-d*8f),Mathf.Clamp01((.087f-d)*54f));
                    ink+=Color.white*Mathf.Clamp01((.04f-d)*26f);
                }
                return ink;
            }
        }

        // One 256 px tile per spell, rebuilt directly from the 4x4 masters.
        // Keep D and E (items, utility and plans) at their original budget.
        // Mipmaps, ASTC and non-readable storage are handled by SavePainting.
        private static Texture2D BakeLegendSigils(string name)
        {
            int page=name switch
            {
                "SigilsA"=>0, "SigilsB"=>1, "SigilsC"=>2,
                "SigilsD"=>3, "SigilsE"=>4, _=>-1
            };
            if(page<0)throw new BuildFailedException("Unexpected spell atlas "+name);
            var source=ReadPainting(name);
            if(source.width!=source.height)throw new BuildFailedException("Expected square ability atlas");
            int cell=page<3?256:192;
            int width=4*cell;
            var result=new Texture2D(width,width,TextureFormat.RGBA32,true);
            var pixels=new Color32[width*width];
            int count=0;
            for(int j=0;j<16;j++)
            {
                int icon=page*16+j;
                int dye=SkirmishView.SkillPigment(icon,out int slot,out int cut,out int edge);
                var frame=new Engraving(slot,cut,edge,dye);
                if(slot>0)count++;
                int cx=j%4,cy=3-j/4;
                for(int y=0;y<cell;y++)
                for(int x=0;x<cell;x++)
                {
                    float u=(x+.5f)/cell-.5f;
                    float v=(y+.5f)/cell-.5f;
                    float r=Mathf.Sqrt(u*u+v*v);
                    var ink=source.GetPixelBilinear((cx+.5f+u*.952f)*.25f,(cy+.5f+v*.952f)*.25f);
                    if(slot>0 && r<=.5f)ink=frame.Inlay(ink,u*2f,v*2f,r*2f);
                    ink.a=Mathf.Clamp01((.49f-r)*cell);
                    pixels[(cy*cell+y)*width+cx*cell+x]=ink;
                }
            }
            if(count!=(page==0?12:page==1?15:page==2?9:0))
                throw new BuildFailedException("Incomplete spell engraving "+name);
            Object.DestroyImmediate(source);
            result.SetPixels32(pixels);
            return SavePainting(result,"Arena"+name);
        }
    }
}
