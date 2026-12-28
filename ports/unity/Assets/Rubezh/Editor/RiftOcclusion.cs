using System;

namespace Rubezh.EditorTools
{
    // Editor-only directional light field. Project scenery into the horizontal
    // intercept of a ray. Moving objects never contribute to the static volume.
    internal sealed class RiftOcclusion
    {
        internal const int Side=768;
        internal const float Span=80f, Floor=-.055f;
        internal const float SlopeX=.4016f, SlopeZ=-.5736f;
        private const float Scale=Side/Span;
        private readonly float[] roof=new float[Side*Side];
        internal readonly struct Point
        {
            internal readonly float U,V,Y;
            internal Point(float x,float y,float z)
            {
                U=(x-(y-Floor)*SlopeX+Span*.5f)*Scale-.5f;
                V=(z-(y-Floor)*SlopeZ+Span*.5f)*Scale-.5f;
                Y=y;
            }
        }

        // Sun-facing depth is the highest intersection, not the number of
        // polygons. Repeating a triangle or changing its winding is harmless.
        internal void Triangle(Point a,Point b,Point c)
        {
            if(Math.Max(a.Y,Math.Max(b.Y,c.Y))<=.08f)return;
            float ax=b.U-a.U,ay=b.V-a.V,bx=c.U-a.U,by=c.V-a.V;
            float area=ax*by-bx*ay;
            if(MathF.Abs(area)<1e-6f)return;
            int x0=Math.Max(0,(int)MathF.Ceiling(Math.Min(a.U,Math.Min(b.U,c.U))));
            int x1=Math.Min(Side-1,(int)MathF.Floor(Math.Max(a.U,Math.Max(b.U,c.U))));
            int z0=Math.Max(0,(int)MathF.Ceiling(Math.Min(a.V,Math.Min(b.V,c.V))));
            int z1=Math.Min(Side-1,(int)MathF.Floor(Math.Max(a.V,Math.Max(b.V,c.V))));
            if(x0>x1 || z0>z1)return;
            for(int z=z0;z<=z1;z++)
            for(int x=x0;x<=x1;x++)
            {
                float u=((x-a.U)*by-(z-a.V)*bx)/area;
                float v=((z-a.V)*ax-(x-a.U)*ay)/area;
                if(u<-.00001f || v<-.00001f || u+v>1.00001f)continue;
                int index=z*Side+x;
                roof[index]=Math.Max(roof[index],a.Y+u*(b.Y-a.Y)+v*(c.Y-a.Y));
            }
        }

        private static float Filter(float[] src,int k,int stride)
        {
            return (6*src[k]+4*(src[k-stride]+src[k+stride])+
                src[k-2*stride]+src[k+2*stride])*(1f/16f);
        }

        internal byte[] Bake()
        {
            // RGBA holds visibility loss at four successive heights on
            // the same light ray. Blur coverage, never the source depth.
            var result=new byte[4*Side*Side];
            var band=new float[roof.Length];
            var temp=new float[roof.Length];
            for(int layer=0;layer<4;layer++)
            {
                float threshold=.08f+.8f*layer;
                for(int k=0;k<roof.Length;k++)
                {
                    float t=Math.Clamp((roof[k]-threshold)*3.125f,0f,1f);
                    band[k]=t*t*(3-2*t);
                }
                for(int z=2;z<Side-2;z++)
                for(int x=2;x<Side-2;x++)
                    temp[z*Side+x]=Filter(band,z*Side+x,1);
                for(int z=2;z<Side-2;z++)
                for(int x=2;x<Side-2;x++)
                {
                    int k=z*Side+x;
                    result[4*k+layer]=(byte)Math.Clamp((int)(255*Filter(temp,k,Side)+.5f),0,255);
                }
            }
            return result;
        }

        // Mark a small neighbourhood of raised canopies on the light plane.
        // Leave lanes, open water and low ground cover out of the mist draw.
        internal const int Grid=64;
        internal static float[] Margins(byte[] field)
        {
            const int stride=Grid+1;
            var weights=new float[stride*stride];
            for(int z=1;z<Grid;z++)
            for(int x=1;x<Grid;x++)
            {
                int cx=x*(Side/Grid),cz=z*(Side/Grid);
                float best=0;
                for(int dz=-10;dz<=10;dz+=2)
                for(int dx=-10;dx<=10;dx+=2)
                {
                    int k=4*((cz+dz)*Side+cx+dx);
                    float roof=(field[k+1]*.45f+field[k+2]*.55f)/255f;
                    float falloff=Math.Max(0f,1-(dx*dx+dz*dz)/125f);
                    best=Math.Max(best,roof*falloff);
                }
                weights[z*stride+x]=best;
            }
            return weights;
        }
    }
}
