// Editor-only field painter. The macro atlas contains the layer blending,
// contact shadows, stone courses, water masks and carved tower courtyards.
using System;
using System.Collections.Generic;

namespace Rubezh.EditorTools
{
    internal sealed class JadeCartography
    {
        internal const float Reach = 40f;
        const int Steps = 640;
        const int Side = Steps + 1;
        readonly Field[] atlas = new Field[Side*Side];
        readonly List<Ridge> lines = new List<Ridge>();
        readonly List<Island> places = new List<Island>();
        readonly byte[] source;
        readonly int size;
        readonly float half;

        internal JadeCartography(byte[] rgba,int extent,float halfWidth)
        {
            if(extent<512 || rgba.Length!=extent*extent*4)throw new ArgumentException("Missing paint samples");
            if(!(halfWidth>0 && halfWidth<=Reach-2))throw new ArgumentException("Missing terrain margin");
            source=rgba;size=extent;half=halfWidth;
        }

        // Along and Bank are measured in metres in the local frame of a
        // lane. At each bend the half angle bisects the mitre of two slabs.
        struct Ridge
        {
            internal float X,Z,U,V,Length,From,TiltA,TiltB,Half;
            internal int Course;
            internal bool Road;
        }
        internal enum Kind { Bed, Brush, Post, Clearing, Spring, Grotto, Well }
        enum Den { None, Geode, Tusk, Leaf, Opal }
        struct Island { internal Kind Kind; internal Den Motif; internal float X,Z,Radius,Depth,U,V; }
        struct Field
        {
            internal float Road, Trail, Green, Shadow, Lake, Sand, Along, Bank, CourseMask, Well, Cliff;
            internal int Tower,Camp,Fountain;
            internal bool Grotto;
            internal static Field Blend(Field a,Field b,float t) => new Field {
                Road=Lerp(a.Road,b.Road,t), Trail=Lerp(a.Trail,b.Trail,t),
                Green=Lerp(a.Green,b.Green,t), Shadow=Lerp(a.Shadow,b.Shadow,t),
                Along=Lerp(a.Along,b.Along,t), Bank=Lerp(a.Bank,b.Bank,t),
                CourseMask=Lerp(a.CourseMask,b.CourseMask,t),
                Lake=Lerp(a.Lake,b.Lake,t), Sand=Lerp(a.Sand,b.Sand,t),
                Well=Lerp(a.Well,b.Well,t), Cliff=Lerp(a.Cliff,b.Cliff,t),
                Fountain=t<.5f?a.Fountain:b.Fountain, Grotto=t<.5f?a.Grotto:b.Grotto,
                Tower=t<.5f?a.Tower:b.Tower,
                Camp=t<.5f?a.Camp:b.Camp };
        }

        // Static silhouettes are rasterized once by the editor at half the
        // final texel density. There is no shadow atlas in the player.
        const int ShadeSide=1536;
        readonly float[] shade=new float[ShadeSide*ShadeSide];
        readonly float[] contact=new float[ShadeSide*ShadeSide];
        readonly float[] middle=new float[ShadeSide*ShadeSide];
        // Camera-space reflections of the static banks are baked once. The
        // player reuses the same colour read for refracted stone and foliage.
        readonly float[] mirror=new float[ShadeSide*ShadeSide];
        internal readonly struct Caster
        {
            internal readonly float X,Z,H;
            internal Caster(Caster sun)
            {
                const float scale=ShadeSide/(2*Reach);
                H=sun.H;
                X=sun.X+.4016f*H*scale;
                Z=sun.Z-(.5736f+9.35f/11.9f)*H*scale;
            }
            internal Caster(float x,float y,float z)
            {
                const float scale=ShadeSide/(2*Reach);
                H=y+.055f;
                // Ground projection of the 55°, -35° key light from CreateScene.
                X=(x-.4016f*H+Reach)*scale-.5f;
                Z=(z+.5736f*H+Reach)*scale-.5f;
            }
        }

        internal void Cast(Caster[] points,int[] triangles,float opacity)
        {
            CastLayer(points,triangles,opacity,false);
            var reflected=new Caster[points.Length];
            for(int i=0;i<points.Length;i++)reflected[i]=new Caster(points[i]);
            CastLayer(reflected,triangles,opacity,true);
        }

        void CastLayer(Caster[] points,int[] triangles,float opacity,bool image)
        {
            for(int i=0;i<triangles.Length;i+=3)
            {
                var a=points[triangles[i]];
                var b=points[triangles[i+1]];
                var c=points[triangles[i+2]];
                float height=Math.Max(a.H,Math.Max(b.H,c.H));
                if(height<=.025f)continue;
                int left=Math.Max(0,(int)MathF.Ceiling(Math.Min(a.X,Math.Min(b.X,c.X))));
                int right=Math.Min(ShadeSide-1,(int)MathF.Floor(Math.Max(a.X,Math.Max(b.X,c.X))));
                int bottom=Math.Max(0,(int)MathF.Ceiling(Math.Min(a.Z,Math.Min(b.Z,c.Z))));
                int top=Math.Min(ShadeSide-1,(int)MathF.Floor(Math.Max(a.Z,Math.Max(b.Z,c.Z))));
                if(left>right || bottom>top)continue;
                float u=b.X-a.X,v=b.Z-a.Z,m=c.X-a.X,n=c.Z-a.Z;
                float area=u*n-v*m;
                if(Math.Abs(area)<.00001f)continue;
                float sign=area>0?1:-1;
                float dh1=(b.H-a.H)/area,dh2=(c.H-a.H)/area;
                for(int y=bottom;y<=top;y++)
                {
                    float s=(left-a.X)*n-(y-a.Z)*m,t=(y-a.Z)*u-(left-a.X)*v;
                    for(int x=left;x<=right;x++,s+=n,t-=v)
                    {
                        if(s*sign<0 || t*sign<0 || (area-s-t)*sign<0)continue;
                        int k=y*ShadeSide+x;
                        // Interpolate height in the projected triangle. A low
                        // stone touching the ground wins under a high canopy.
                        float h=a.H+s*dh1+t*dh2;
                        float weight=opacity*S(.025f,.24f,h);
                        if(image)
                        {
                            mirror[k]=Math.Max(mirror[k],weight*S(.05f,.52f,h));
                            continue;
                        }
                        float near=weight*(1f-S(.28f,1.52f,h));
                        float belowCrown=weight*(1f-S(1.59f,3.54f,h));
                        shade[k]=Math.Max(shade[k],weight);
                        contact[k]=Math.Max(contact[k],near);
                        middle[k]=Math.Max(middle[k],belowCrown);
                    }
                }
            }
        }

        internal float Reflection(float x,float z)=>Occlusion(mirror,x,z);

        internal float[] Penumbra()
        {
            // Cumulative coverage: contact <= middle <= shade. Their
            // differences partition the light once, even with overlapping
            // meshes. Widen the filter from roots to walls to high crowns.
            var result=new float[shade.Length];
            var scratch=new float[shade.Length];
            void Blur(float[] src,float[] dest,int stride,int row,int step)
            {
                int d=step*stride;
                for(int j=0;j<ShadeSide;j++)
                {
                    int start=j*row;
                    for(int i=step*2;i<ShadeSide-step*2;i++)
                    {
                        int k=start+i*stride;
                        dest[k]=(src[k-2*d]+src[k+2*d]+4*(src[k-d]+src[k+d])+6*src[k])*.0625f;
                    }
                }
            }
            Blur(contact,scratch,1,ShadeSide,1);
            Blur(scratch,result,ShadeSide,1,1);
            var layer=new float[shade.Length];
            void Diffuse(float[] upper,float[] lower,int radius)
            {
                for(int i=0;i<layer.Length;i++)layer[i]=upper[i]-lower[i];
                for(int step=1;step<=radius;step*=2)
                {
                    // Clear unused borders before increasing the stride.
                    Array.Clear(scratch,0,scratch.Length);
                    Blur(layer,scratch,1,ShadeSide,step);
                    Array.Clear(layer,0,layer.Length);
                    Blur(scratch,layer,ShadeSide,1,step);
                }
                for(int i=0;i<result.Length;i++)result[i]=Math.Min(.255f,result[i]+layer[i]);
            }
            Diffuse(middle,contact,2);
            Diffuse(shade,middle,4);
            return result;
        }

        internal static float Occlusion(float[] mask,float x,float z)
        {
            const float scale=ShadeSide/(2*Reach);
            float a=(x+Reach)*scale-.5f,b=(z+Reach)*scale-.5f;
            int i=(int)a,j=(int)b;
            if(i<1 || j<1 || i>=ShadeSide-1 || j>=ShadeSide-1)return 0;
            int k=j*ShadeSide+i;
            return Lerp(Lerp(mask[k],mask[k+1],a-i),Lerp(mask[k+ShadeSide],mask[k+ShadeSide+1],a-i),b-j);
        }

        readonly struct Dye
        {
            internal readonly float R,G,B;
            internal Dye(float r,float g,float b) { R=r;G=g;B=b; }
            internal Dye Tint(float r,float g,float b) => new Dye(R*r,G*g,B*b);
            internal Dye Shade(float v) => Tint(v,v,v);
            internal Dye Mix(Dye c,float v) => new Dye(Lerp(R,c.R,v),Lerp(G,c.G,v),Lerp(B,c.B,v));
        }

        internal void Segment(float x,float z,float u,float v,float width,bool road)
        {
            u-=x;v-=z;
            float length=MathF.Sqrt(u*u+v*v);
            if(!(length>.03f && width>0))throw new ArgumentException("Degenerate terrain path");
            var part=new Ridge {X=x,Z=z,U=u/length,V=v/length,Length=length,Half=width*.5f,Road=road};
            if(road && lines.Count>0)
            {
                int i=lines.Count-1;
                var prev=lines[i];
                part.Course=prev.Course+1;
                if(prev.Road && Math.Abs(prev.X+prev.U*prev.Length-x)<.001f &&
                    Math.Abs(prev.Z+prev.V*prev.Length-z)<.001f)
                {
                    part.Course=prev.Course;
                    float cosine=prev.U*part.U+prev.V*part.V;
                    if(cosine<-.8f)throw new ArgumentException("Reversed paving join");
                    float bend=(prev.U*part.V-prev.V*part.U)/(1+cosine);
                    prev.TiltB=bend;
                    part.TiltA=-bend;
                    part.From=prev.From+prev.Length;
                    lines[i]=prev;
                }
            }
            lines.Add(part);
        }

        internal void Place(Kind kind,float x,float z,float r,float depth=0)
        {
            if(!(r>0) || (kind==Kind.Brush && !(depth>0)))throw new ArgumentException("Invalid terrain radius");
            var place=new Island {Kind=kind,X=x,Z=z,Radius=r,Depth=depth};
            if(kind==Kind.Post)
            {
                float best=float.MaxValue;
                foreach(var line in lines)
                {
                    if(!line.Road)continue;
                    float a=x-line.X,b=z-line.Z;
                    float u=Math.Min(line.Length,Math.Max(0,a*line.U+b*line.V));
                    a-=u*line.U;b-=u*line.V;
                    if(a*a+b*b>=best)continue;
                    best=a*a+b*b;
                    place.U=line.U;place.V=line.V;
                }
            }
            places.Add(place);
        }

        // A den belongs to the reward in the simulation. Never infer the
        // species from a quadrant or the current visibility of the monster.
        internal void PlaceCamp(string reward,float x,float z)
        {
            var motif=reward switch {
                "purple" => Den.Geode, "orange" => Den.Tusk,
                "small" => Den.Leaf, "special" => Den.Opal,
                _ => throw new ArgumentException("Unknown Jade camp "+reward)
            };
            places.Add(new Island { Kind=Kind.Clearing,Motif=motif,X=x,Z=z,
                Radius=(motif==Den.Geode || motif==Den.Tusk)?2.75f:1.75f });
        }

        static float Clip(float x) => x<0?0:x>1?1:x;
        static float Lerp(float a,float b,float t) => a+(b-a)*t;
        static float Ease(float v) => v*v*(3-2*v);
        static float S(float a,float b,float v) => Ease(Clip((v-a)/(b-a)));
        static float Fold(float v)
        {
            v-=2f*MathF.Floor(.5f*v);
            return 1f-Math.Abs(1f-v);
        }
        static float Hash(int x,int y)
        {
            unchecked
            {
                uint h=(uint)x*2654435761u+(uint)y*2246822519u+34123u;
                h=(h^(h>>13))*3266489917u;
                return ((h^(h>>16))&0xffff)/65535f-.5f;
            }
        }
        static float Noise(float x,float z)
        {
            int i=(int)MathF.Floor(x),j=(int)MathF.Floor(z);
            float u=Ease(x-i),v=Ease(z-j);
            return Lerp(Lerp(Hash(i,j),Hash(i+1,j),u),Lerp(Hash(i,j+1),Hash(i+1,j+1),u),v);
        }
        static float Hypot(float x,float z) => MathF.Sqrt(x*x+z*z);
        static float Arc(float d,float centre,float width) => S(width+.026f,width-.022f,Math.Abs(d-centre));

        // The detail texture repeats once every four metres. Wrap the noise
        // lattice itself (including negative coordinates) so the first and
        // last texels are neighbours at every mip, even on a diagonal stamp.
        static float Grain(float u,float v,int period,int salt)
        {
            float x=period*u,y=period*v;
            int i=(int)MathF.Floor(x),j=(int)MathF.Floor(y);
            float a=Ease(x-i),b=Ease(y-j);
            int i0=(i&(period-1))+salt,i1=((i+1)&(period-1))+salt;
            int j0=(j&(period-1))-salt,j1=((j+1)&(period-1))-salt;
            return Lerp(Lerp(Hash(i0,j0),Hash(i1,j0),a),
                        Lerp(Hash(i0,j1),Hash(i1,j1),a),b);
        }

        internal const int DetailSize=512;
        internal static byte[] BakeDetail()
        {
            // Packed linear data. RG holds signed surface slopes, B bends
            // the water highlights and A separates porous and polished cuts.
            var result=new byte[DetailSize*DetailSize*4];
            var height=new float[DetailSize*DetailSize];
            for(int y=0;y<DetailSize;y++)
            for(int x=0;x<DetailSize;x++)
            {
                float u=(x+.5f)/DetailSize,v=(y+.5f)/DetailSize;
                float curl=Grain(u,v,8,13), grain=Grain(u,v,64,5);
                float cut=Grain(u+v,v-u,16,27)+.35f*curl+.18f*grain;
                float groove=Arc(cut,-.065f,.042f);
                float lip=Arc(cut,.009f,.047f);
                float rough=Grain(u,v,128,39);
                float stroke=Grain(u-v,u+v+.14f*curl,32,89);
                float moss=Grain(u+v,3*u-4*v+.084f*curl,16,1);
                int i=y*DetailSize+x;
                height[i]=.46f*cut+.32f*stroke+.31f*moss+.24f*grain+.17f*rough+.13f*(lip-groove);
                float pores=.5f+.41f*moss+.38f*stroke+.27f*grain+.38f*groove-.28f*lip;
                result[4*i+2]=(byte)(255*Clip(.5f+.69f*curl+.54f*cut));
                result[4*i+3]=(byte)(255*Clip(pores));
            }
            // Wrap the central difference itself. Storing slopes allows
            // the mip chain to flatten distant normals without bias.
            const int last=DetailSize-1;
            float H(int x,int y)=>height[(y&last)*DetailSize+(x&last)];
            for(int y=0;y<DetailSize;y++)
            for(int x=0;x<DetailSize;x++)
            {
                int p=4*(y*DetailSize+x);
                result[p]=(byte)(255*Clip(.5f+H(x-2,y)-H(x+2,y)));
                result[p+1]=(byte)(255*Clip(.5f+H(x,y-2)-H(x,y+2)));
            }
            return result;
        }

        // The long coves lie along the diagonal. The paint and the flooded
        // stair use the same shoreline, including its little inlets.
        static float SpringEdge(float x,float z,float radius,bool guardian)
        {
            float u=(x-z)*(guardian?-.70710678f:.70710678f),v=(x+z)*.70710678f;
            float bend=.52f*MathF.Sin(u*.82f)+.23f*MathF.Cos(v*.59f-u*.63f);
            return Hypot(u*.82f,(v+bend)*1.13f)-radius+
                .27f*MathF.Sin(v*1.24f+.9f*u)+.18f*MathF.Sin(u*1.44f-1.13f*v);
        }

        internal static float SpringRadius(float angle,float radius,bool guardian)
        {
            float x=MathF.Cos(angle),z=MathF.Sin(angle);
            float near=0,far=radius*2;
            for(int i=0;i<12;i++)
            {
                float d=(near+far)*.5f;
                if(SpringEdge(x*d,z*d,radius,guardian)>0)far=d;
                else near=d;
            }
            return (near+far)*.5f;
        }

        Field Measure(float x,float z)
        {
            var f=new Field {Road=16,Trail=16,Lake=16,Well=16,Cliff=16,Tower=-1,Camp=-1,Fountain=-1};
            float nearest=16,second=16,tower=6f,camp=4f;
            int course=-1;
            for(int i=0;i<lines.Count;i++)
            {
                var l=lines[i];
                float a=x-l.X,b=z-l.Z;
                float u=a*l.U+b*l.V,v=b*l.U-a*l.V;
                float beyond=Math.Max(0,Math.Max(-u,u-l.Length));
                float offset=Hypot(v,beyond)-l.Half;
                if(!l.Road){ f.Trail=Math.Min(f.Trail,offset);continue; }
                f.Road=Math.Min(f.Road,offset);
                if(offset>3f)continue;
                // Texture coordinates follow the same route through bends.
                // Both segment ends meet on the shared bevel, not a UV wrap.
                float start=u+v*l.TiltA,end=l.Length-u-v*l.TiltB;
                if(start<-.00001f || end<-.00001f)continue;
                if(l.Course!=course)second=Math.Min(second,Math.Max(offset,nearest));
                if(offset>nearest)continue;
                nearest=offset;
                course=l.Course;
                f.Along=l.From+l.Length*Clip(start/Math.Max(.001f,start+end));
                f.Bank=v;
            }
            // Fade into a continuous courtyard where the three routes
            // meet. Different course coordinates must never blend into a cut.
            f.CourseMask=course<0?0:S(.18f,1.08f,second);
            for(int i=0;i<places.Count;i++)
            {
                var p=places[i];
                float a=x-p.X,b=z-p.Z;
                if(Math.Abs(a)>12 || Math.Abs(b)>12)continue;
                float d=Hypot(a,b),edge=d-p.Radius;
                switch(p.Kind)
                {
                    case Kind.Clearing:
                        if(d<camp){camp=d;f.Camp=i;}
                        float c=Hypot(a*.88f,b*1.04f)-p.Radius+.27f*MathF.Sin(a*.93f+b*.84f);
                        f.Trail=Math.Min(f.Trail,c);
                        f.Sand=Math.Max(f.Sand,S(.87f,-.8f,c));
                        break;
                    case Kind.Spring:
                    case Kind.Grotto:
                        float shore=SpringEdge(a,b,p.Radius,p.Kind==Kind.Grotto);
                        if(shore<f.Lake){f.Lake=shore;f.Grotto=p.Kind==Kind.Grotto;}
                        f.Sand=Math.Max(f.Sand,S(1.05f,.1f,shore));
                        break;
                    case Kind.Well:
                        if(edge<f.Well){f.Well=edge;f.Fountain=i;}
                        f.Road=Math.Min(f.Road,edge-.58f);
                        break;
                    case Kind.Post:
                        if(d<tower){tower=d;f.Tower=i;}
                        f.Shadow=Math.Max(f.Shadow,.33f*S(.61f,-.22f,edge));
                        break;
                    case Kind.Brush:
                        // An elongated hiding place must not cast a circular
                        // spot on the exposed ground beside a narrow trail.
                        float brush=(Hypot(a/p.Radius,b/p.Depth)-1)*Math.Min(p.Radius,p.Depth);
                        f.Green=Math.Max(f.Green,.69f*S(1.48f,-.43f,brush));
                        f.Shadow=Math.Max(f.Shadow,.24f*S(1.04f,-.21f,brush));
                        break;
                    default:
                        f.Cliff=Math.Min(f.Cliff,edge);
                        f.Green=Math.Max(f.Green,.97f*S(2.84f,-.21f,edge));
                        f.Shadow=Math.Max(f.Shadow,.38f*S(1.47f,-.32f,edge));
                        break;
                }
            }
            float exterior=Math.Max(Math.Abs(x),Math.Abs(z))-half;
            f.Green=Math.Max(f.Green,S(-2.8f,1.3f,exterior));
            f.Shadow=Math.Max(f.Shadow,S(-1.14f,3.8f,exterior)*.42f);
            return f;
        }

        Dye Raw(int i) => new Dye(source[i],source[i+1],source[i+2]);
        // A padded mirror keeps the four authored swatches isolated.
        Dye Tile(int east,int north,float u,float v)
        {
            float x=(east*.5f+.009f+.482f*Fold(u))*size;
            float z=(north*.5f+.009f+.482f*Fold(v))*size;
            int i=(int)x,j=(int)z,k=(i+j*size)*4,h=k+4*size;
            return Raw(k).Mix(Raw(k+4),x-i).Mix(Raw(h).Mix(Raw(h+4),x-i),z-j);
        }

        // A weathered four-pointed dais. These grooves are part of the floor
        // and stay in place when a tower falls. The wings follow the lane.
        static Dye Court(Island post,float x,float z,Dye baseColor,Dye stone,float weather)
        {
            float a=x-post.X,b=z-post.Z;
            float u=Math.Abs(a*post.U+b*post.V),v=Math.Abs(b*post.U-a*post.V);
            float r=Hypot(u,v)-post.Radius;
            if(r>2.65f)return baseColor;
            float p=Math.Max(u,v)-post.Radius,q=Math.Min(u,v);
            float shoulder=1.36f+.13f*S(.76f,.30f,q);
            float vane=p+.72f*q;
            float edge=Math.Min(r-shoulder,Math.Max(vane-2.06f,q-.74f));
            var patina=new Dye(88,108,99);
            var brass=new Dye(185,157,94);
            var ivory=new Dye(206,200,155);
            var inlay=stone.Mix(new Dye(133,150,133),.32f);
            // Pale sandstone ring, cutouts, and a narrow lip of gilt along
            // the four axes. The dark edge faces away from the sun.
            float arm=S(1.37f,1.43f,vane)*S(.69f,.64f,q);
            float surround=S(.15f,.23f,r)*S(.99f,.94f,r);
            inlay=inlay.Mix(patina,surround*.29f);
            inlay=inlay.Mix(patina,.49f*arm+Arc(r,1.23f,.049f)*.38f);
            float corner=Math.Abs(p+post.Radius-q)*.7071f;
            float joint=Math.Max(Arc(corner,0,.027f)*S(.18f,.31f,r),Arc(q,.68f,.024f)*S(1.04f,1.12f,r));
            joint=Math.Max(joint,Math.Max(Arc(r,.27f,.045f),Arc(r,.97f,.039f)));
            float notch=Math.Max(Arc(q,.59f,.026f),Arc(vane,1.90f,.038f))*arm;
            inlay=inlay.Mix(new Dye(52,79,78),Math.Max(joint,notch)*.63f);
            float pale=Arc(r,.36f,.023f)+Arc(r,1.035f,.020f)+Arc(edge,-.073f,.041f);
            inlay=inlay.Mix(ivory,.51f*Clip(pale));
            // Narrow pointed lozenges and a short fillet. Broken segments
            // leave clear stone between the silhouette and the gold detail.
            float jewel=1.28f*Math.Abs(p-.62f)+q;
            float braid=Math.Max(Arc(r,.80f,.04f)*S(.41f,.59f,q)*S(.22f,.4f,corner),
                Math.Max(S(.41f,.35f,jewel),S(.49f,.43f,Math.Abs(p-1.42f)*1.5f+q)));
            inlay=inlay.Mix(brass,braid*.84f);
            inlay=inlay.Mix(ivory,S(.27f,.19f,jewel));
            // Leave a cut keystone under the tower. Once the post has
            // fallen, the radial joints stop at its rim instead of crossing.
            float key=Math.Max(u,v)+q*.63f;
            inlay=inlay.Mix(patina,S(1.01f,.91f,key)*.77f);
            inlay=inlay.Mix(brass,Arc(key,.84f,.043f)*.56f);
            inlay=inlay.Shade((.99f+weather*.088f)*(1-.28f*Arc(edge,.012f,.04f)));
            return baseColor.Mix(patina,.27f*S(.45f,.13f,edge)).Mix(inlay,S(.075f,.017f,edge));
        }

        // Fallen pieces of a vaulted border in the undergrowth. The arch
        // opens towards the centre of the field and has two broken ends,
        // so it does not read as a target reticle or an ability radius.
        static Dye Ruins(Island camp,float x,float z,Dye ground,Dye mineral,float wear,float macro)
        {
            float a=x-camp.X,b=z-camp.Z;
            float r=Hypot(a,b)/camp.Radius;
            if(r>1.08f)return ground;
            float u=a*camp.X+b*camp.Z,v=b*camp.X-a*camp.Z;
            float angle=MathF.Atan2(v,u);
            // Stagger the broken wings instead of enclosing the den with
            // a complete targeting ring. Each set of stones echoes its
            // occupant's crest, with a quiet footprint under the actor.
            float span=Math.Abs(MathF.Sin(angle));
            float count=10f,reach=.80f;
            var glaze=new Dye(172,154,83);
            switch(camp.Motif)
            {
                case Den.Geode: count=8; glaze=new Dye(158,133,185); break;
                case Den.Tusk: count=6; reach=.76f; glaze=new Dye(214,129,67); break;
                case Den.Leaf: count=5; reach=.82f; glaze=new Dye(149,184,81); break;
                case Den.Opal: count=7; glaze=new Dye(83,176,161); break;
            }
            float piece=Fold(angle*(count/MathF.PI)+.26f);
            float t=1f-piece;
            float radius=r-reach+.032f*wear;
            float inlay=Math.Abs(radius+.11f);
            float shape;
            switch(camp.Motif)
            {
                case Den.Geode: // Sharp lozenges.
                    shape=1.48f*inlay+.205f*t-.195f;
                    break;
                case Den.Tusk: // Inward curving tusks with broad roots.
                    float sweep=radius+.08f+.14f*t*t;
                    shape=Math.Max(Math.Abs(sweep)-.136f*(1-.79f*t),t-.90f);
                    break;
                case Den.Leaf: // Paired, pointed leaves at the water's edge.
                    shape=inlay+.18f*t*t-.153f;
                    break;
                case Den.Opal: // Round overlapping scales.
                    shape=Hypot(radius+.099f,.166f*t)-.139f;
                    break;
                default:
                    shape=Math.Max(inlay-.125f,t-.81f);
                    break;
            }
            float intact=S(.13f,.61f,span+.18f*macro);
            float body=S(.012f,-.020f,shape)*intact;
            var stone=mineral.Mix(new Dye(62,95,84),.67f);
            float vein=camp.Motif==Den.Leaf?Arc(t,0,.066f):S(.12f,.064f,inlay+.18f*t);
            stone=stone.Mix(glaze,.24f+vein*.63f);
            float colourBar=Arc(shape,-.065f,.026f)*S(.65f,.14f,t);
            stone=stone.Mix(glaze.Shade(1.26f),.86f*colourBar);
            float key=.5f+.48f*MathF.Cos(angle+.43f);
            stone=stone.Shade(.96f+.20f*key+.22f*Arc(shape,-.04f,.018f));
            ground=ground.Mix(new Dye(42,72,65),.62f*S(.057f,-.023f,shape)*intact);
            return ground.Mix(stone,.91f*body);
        }

        // A ribbon of fitted basalt and limestone running inside the actual
        // width of each course. The seams are staggered rather than repeated
        // across the lane, and cut away where the woodland paths meet it.
        static Dye Colonnade(Field f,Dye tile,Dye inset,Dye metal,float grit,float weather,float wing)
        {
            float mask=f.CourseMask*S(.32f,2.4f,f.Well)*S(.05f,-.5f,f.Road);
            if(mask<=0)return tile;
            float b=Math.Abs(f.Bank);
            float across=b+.04f*grit+.035f*weather;
            float cut=across-1.11f;
            float along=f.Along+.041f*weather+.022f*grit;
            // Each pair of mirror-image central flags has a common chamfer.
            float joint=Fold(along/1.49f+.18f*across)*1.49f;
            float toe=joint-.19f*S(.76f,1.10f,across);
            float seam=Math.Min(Math.Abs(cut),Math.Abs(toe));
            float visible=S(1.33f,1.05f,b);
            float wash=S(-.36f,.51f,weather);
            float lip=Arc(seam,.107f,.035f);
            float notch=S(.078f,.025f,seam);
            float jointLight=lip*.085f-notch*(.15f+.09f*wash);
            tile=tile.Shade(1+mask*visible*(jointLight+.055f-.036f*joint));
            // A pair of flags came from one cut. Follow the join through
            // bends, then vary the grain direction and mineral stain per cut.
            float course=along/2.98f+.09f*across;
            int row=(int)MathF.Floor(course);
            float bed=Hash(row,23);
            float vein=across*(1.08f+.73f*bed)+along*.74f+weather*.68f+grit*.13f+bed*4;
            float band=Fold(vein);
            float cloud=S(.29f,.92f,band);
            float quartz=Arc(band,.69f,.036f)+.67f*Arc(band,.83f,.022f);
            float patch=S(-.13f,.29f,weather*.61f+grit*.25f+bed);
            float crown=S(1.17f,.91f,across)*mask;
            float chip=seam+.064f*grit+.035f*weather;
            float patina=S(.22f,.01f,chip)*S(-.02f,.34f,grit-.71f*weather);
            float split=Arc(chip,.02f,.027f);
            float tint=crown*(.23f*bed+.092f*(cloud-.5f)+.115f*quartz*patch);
            tile=tile.Tint(1+tint+.045f*crown*bed,1+tint,1+tint-.11f*crown*bed)
                .Shade(1+mask*visible*(.092f*Arc(chip,.11f,.039f)-.174f*split))
                .Mix(inset.Shade(.75f),.51f*patina*visible*mask);
            // A split travels from the nearest seam, forks into the stone
            // and fades out before reaching the opposing joint. Age and moss
            // vary from one cut to the next, including opposite road edges.
            float weathered=S(-.31f,.34f,bed+.59f*weather-.36f*grit);
            float line=along-.21f*across+.098f*Fold(3.21f*across+bed)+.052f*grit;
            float crack=Fold(line/1.49f-.16f*bed)*1.49f;
            float leak=S(.82f,.46f,Math.Abs(across-1.08f))*crown;
            float fork=Arc(crack,.61f*(across-.53f),.024f)*S(.46f,.58f,across);
            float chipped=Clip(Arc(crack,0,.042f)+fork)*leak*weathered;
            float moss=Clip(S(.159f,.012f,chip)+.63f*chipped)
                *weathered*visible*mask*S(.31f,.97f,across);
            var sprig=new Dye(37,76,59).Mix(new Dye(154,178,91),S(-.04f,.46f,grit+.29f*weather));
            tile=tile.Shade(1-.35f*chipped+.113f*Arc(crack,.067f,.028f)*leak*weathered)
                .Mix(sprig,.76f*moss);
            // Broad fan of tapered stones on the shoulders. The bronze and
            // blue-green insets end before the paths, keeping exits open.
            float side=mask*S(.19f,1.16f,f.Trail)*S(.85f,1.39f,across);
            if(side<=0)return tile;
            float w=-f.Road+.053f*weather+.021f*grit;
            float chevron=Fold((along+.62f+.48f*Math.Abs(w-1.53f))*.483f)*2.07f;
            float point=Math.Abs(w-1.51f)+.29f*chevron;
            float face=S(.52f,.39f,point);
            float outline=Arc(point,.505f,.052f);
            float crest=Arc(point,.346f,.053f);
            float worn=.72f+.19f*wash+.08f*grit;
            float outer=S(2.03f,1.80f,w);
            float block=Fold((along-.43f*w)*1.05f);
            float gap=S(.117f,.023f,block);
            var fan=tile.Mix(inset,.105f+.21f*outer);
            fan=fan.Shade(1+.12f*(.57f-block)+outer*(.12f*Arc(block,.17f,.057f)-.23f*gap));
            float seat=Hash((int)MathF.Floor((along-.43f*w)*.525f),f.Bank<0?4:8);
            float relief=.18f*seat+.092f*(cloud-.5f)+.08f*quartz*wash;
            fan=fan.Shade(1+relief+.13f*Arc(block,.17f,.044f)-.14f*gap)
                .Mix(inset.Shade(.72f),Clip(worn*(.95f*face+outline)));
            float facet=1+.22f*S(1.46f,1.60f,w)-.24f*S(1.60f,1.46f,w);
            fan=fan.Mix(metal.Shade(facet),worn*Clip(.91f*crest+.77f*S(.215f,.142f,point)));
            float flange=Arc(w,2.09f,.056f)*S(1.87f,1.14f,chevron);
            fan=fan.Mix(metal,worn*flange*.8f);
            float bevel=Fold((along-.43f*w)*1.05f+.42f*seat);
            float insetRim=Arc(w,1.10f,.054f)+Arc(w,.67f,.055f);
            float ornament=S(.76f,.88f,w)*S(1.07f,.93f,w)*Arc(bevel,.43f,.073f);
            float patinated=Clip(.55f+.59f*grit+.72f*weather);
            fan=fan.Mix(inset,Clip(S(1.21f,1.12f,w)*S(.59f,.71f,w)*.50f))
                .Mix(metal,Clip(.68f*ornament+.39f*insetRim)*(.71f+.21f*patinated));
            fan=fan.Mix(sprig,Clip((.5f*gap+.21f*outer)*patinated*weathered));
            return tile.Mix(fan,side*(.83f+.09f*Math.Abs(wing)));
        }

        // Two interlocked falcon wings mark the precise middle of the
        // central lane. This is a fixed stone mosaic with an open silhouette,
        // never a circular decal that might suggest a range or hazard.
        static Dye MidMosaic(Dye paving,float x,float z,float weather,float grit)
        {
            float u=Math.Abs(x+z)*.707107f,v=Math.Abs(x-z)*.707107f;
            float diamond=.61f*u+v;
            if(diamond>2.91f||u>3.86f)return paving;
            float nick=.043f*weather+.022f*grit;
            float blade=diamond+nick;
            float span=1.48f*u-.74f*v;
            float spine=blade-1.21f;
            float tile=Fold((u-.53f*v)*2.36f+nick);
            float feather=Math.Max(1.46f*v-.33f*u-1.72f,
                Math.Max(blade-2.6f,.68f-.97f*v-.51f*u));
            feather=Math.Max(feather,-spine+.25f);
            float cut=Math.Max(feather,.079f-tile);
            float shell=S(.081f,-.025f,cut)*S(.14f,.34f,v)*S(3.83f,3.54f,u);
            var bronze=new Dye(180,151,87).Mix(new Dye(226,213,157),S(.13f,.64f,tile));
            var jade=new Dye(45,96,98).Mix(new Dye(110,155,137),tile);
            float bevel=Arc(cut,-.10f,.052f)+Arc(blade,2.39f,.04f);
            var plume=jade.Mix(bronze,Clip(.16f+.84f*bevel)).Shade(.9f+.14f*weather);
            var result=paving.Mix(plume,shell*.85f);
            float seal=Clip(S(.023f,-.045f,spine)+.82f*Arc(spine,.121f,.044f));
            var gem=jade.Mix(bronze,Clip(Arc(blade,.98f,.062f)+S(.66f,.55f,blade)));
            gem=gem.Mix(new Dye(63,142,136),.86f*S(.39f,.31f,blade));
            return result.Mix(gem.Shade(.96f+.115f*weather+.16f*S(.51f,-.51f,span)),.82f*seal);
        }

        // A broken apron of tumbled pavers. Staggered edges start just
        // inside the path and fade out before the compacted centre.
        static Dye Footway(Dye soil,Dye mineral,float x,float z,float trail,float edge,float grit,float cliff)
        {
            if(trail< -1.61f||trail>.49f)return soil;
            float bank=S(-1.61f,-.78f,trail)*S(.46f,-.43f,trail)*S(-.03f,.42f,cliff);
            if(bank<=0)return soil;
            float row=(.63f*x+.78f*z)*1.57f+.14f*edge;
            int j=(int)MathF.Floor(row);
            float col=(.78f*x-.63f*z)*1.17f+Hash(73,j)+.033f*edge;
            int i=(int)MathF.Floor(col);
            float seed=Hash(i,j);
            float intact=S(-.29f,.19f,seed+edge*.22f)*bank;
            float u=col-i-.5f,v=row-j-.5f;
            float a=Math.Abs(u+v*seed*.26f),b=Math.Abs(v-.22f*seed*u);
            float d=Math.Max(Math.Max(a,b),.62f*(a+b))-.388f+.048f*grit+.06f*edge;
            var slab=mineral.Mix(new Dye(193,170,132),.45f+.31f*seed);
            slab=slab.Shade(.94f+.30f*Hash(i+8,j)+.28f*Arc(d,-.096f,.054f)-.22f*v);
            return soil.Shade(1-.32f*intact*S(.108f,.041f,d))
                .Mix(slab,.90f*intact*S(.051f,-.028f,d));
        }

        // Wide courses, shallow steps and an occasional cracked corner. The
        // centre stays quiet to separate creeps and skill effects from the floor.
        static Dye Paving(Field f,Dye stone,float wear,float grit,float macro,float wing)
        {
            // The two wings meet in a common pale jade court. Fade the
            // material across several slabs before reaching either fork.
            float goldWing=Math.Max(0,wing),silverWing=Math.Max(0,-wing);
            var inset=new Dye(78,123,111).Mix(new Dye(119,87,56),goldWing)
                .Mix(new Dye(66,85,122),silverWing);
            var metal=new Dye(217,193,119).Mix(new Dye(245,182,68),goldWing)
                .Mix(new Dye(183,218,237),silverWing);
            stone=stone.Tint(1+.203f*goldWing-.063f*silverWing,1+.019f*goldWing,
                1-.146f*goldWing+.174f*silverWing);
            float bank=Math.Abs(f.Bank);
            float along=f.Along+.027f*grit;
            float offset=along+Math.Max(0,bank-1.38f)*.53f+.38f*Noise(along*.31f,.095f*f.Bank);
            float join=Fold(offset/2.89f+.86f)*2.89f;
            float stripe=Fold((along-.43f)/3.98f)*3.98f;
            float outer=-f.Road;
            float step=1.42f+.18f*S(1.1f,1.39f,join)-.48f*S(2.14f,2.52f,join);
            float d=bank-step;
            float edge=outer-.79f-.26f*S(.24f,.77f,stripe);
            float age=Clip(.55f+macro*.68f+wear*.53f);
            float face=f.CourseMask*S(.45f,1.94f,f.Well);
            float slab=S(1.42f,2.21f,bank)*S(1.79f,2.24f,join)*face;
            float broken=S(.64f,.16f,Math.Abs(bank-1.61f));
            float chip=grit*.023f+.15f*Math.Max(0,wear-.28f);
            float seam=Math.Min(Math.Abs(d+chip),Math.Abs(join-2.87f+.026f*wear));
            float weathering=.13f+.87f*S(-.28f,.21f,macro+.49f*wear+.31f*grit);
            float depth=S(.080f,.016f,seam)*(.13f+.175f*age);
            float lips=S(.029f,.061f,seam)*S(.151f,.068f,seam)*.144f;
            float fault=Hash((int)MathF.Floor(offset/5.78f+.43f),f.Bank<0?-1:1);
            float cross=bank-1.55f+Fold(along*6.45f)*.069f+wear*.09f;
            float fissure=Arc(join+cross*(.81f+fault),2.36f,.019f)*S(.61f,.47f,Math.Abs(cross));
            fissure*=broken*S(-.31f,.04f,fault);
            float mortar=(depth-lips+.19f*fissure)*weathering;
            // Shallow steps with a worn brass lozenge at each joint. Leave
            // gaps where the smaller forest paths spill onto the road.
            float mask=S(-.25f,.76f,f.Trail)*S(.05f,.52f,age)*face;
            float trim=mask*S(.31f,.81f,stripe);
            float cut=Arc(edge,.04f,.044f)+Arc(edge,-.33f,.035f);
            float highlight=Arc(edge,.11f,.05f)+Arc(edge,-.243f,.032f);
            float relief=S(.058f,-.008f,edge)*S(-.32f,-.246f,edge);
            float shade=1-mortar*face-.069f*slab-trim*(.25f*cut-.14f*highlight+.094f*relief);
            float facet=S(.17f,.01f,Math.Abs(d-.12f))*weathering*face;
            stone=stone.Mix(new Dye(146,150,119),.29f*age+.19f*slab);
            stone=stone.Mix(inset,trim*relief*.68f);
            stone=stone.Shade(shade+.08f*facet);
            // Split silver vanes on EXP, solid hammered diamonds on Gold.
            float jewel=Math.Abs(outer-.88f)+.49f*stripe+chip;
            float rim=Arc(jewel,.30f,.048f);
            float vane=Arc(jewel,.48f,.057f)*S(.1f,.26f,stripe);
            float band=Arc(edge,-.058f,.054f)*S(.52f,1.34f,stripe)*S(3.35f,1.7f,stripe);
            float gild=Clip(S(.244f,.17f,jewel)+silverWing*vane+.81f*band+
                goldWing*.68f*Arc(edge,-.23f,.042f)*S(.63f,1.2f,stripe));
            stone=stone.Mix(inset,.54f*S(.38f,.26f,jewel)*mask).Shade(1-.24f*rim*mask);
            stone=stone.Mix(metal.Shade(1-.29f*(outer-.88f)),gild*mask*.88f);
            return Colonnade(f,stone,inset,metal,grit,wear,wing);
        }

        // Eight overlapping petals and a segmented octagonal walk around
        // the core. Keep a break for the exit and fade before the fork.
        static Dye Fountain(Island well,float x,float z,Dye baseColor,float wear)
        {
            float a=x-well.X,b=z-well.Z,r=Hypot(a,b);
            if(r>well.Radius+.5f)return baseColor;
            float u=Math.Max(Math.Abs(a),Math.Abs(b));
            float v=Math.Min(Math.Abs(a),Math.Abs(b));
            float axial=Math.Min(v,.707107f*(u-v));
            float radial=Math.Max(u,.707107f*(u+v));
            float edge=radial-well.Radius+.84f+.033f*wear;
            float petal=axial+.47f*Math.Abs(radial-2.94f);
            float opening=S(.65f,1.59f,axial);
            var teal=new Dye(61,108,109);
            var gold=new Dye(217,183,109);
            float gate=S(.51f,.29f,edge)*S(-.61f,-.41f,edge)*opening;
            float carving=S(.87f,.74f,petal)*S(1.69f,2.32f,r);
            float seam=Arc(petal,.73f,.049f)+Arc(petal,.54f,.037f);
            float glint=Arc(edge,.24f,.05f)+Arc(edge,-.32f,.048f);
            float band=Arc(radial,2.21f,.075f);
            var court=baseColor.Mix(teal,.53f*gate+.42f*carving).Shade(1-.18f*seam);
            court=court.Mix(gold,Clip(gate*glint+.66f*seam*carving+.69f*band));
            return baseColor.Mix(court,S(.48f,-.20f,r-well.Radius));
        }

        // A scatter of chipped slate and smaller fragments on worn verges.
        // Rotate the sampling grid off the world axes, then jitter each group.
        static Dye Scree(Dye ground,float x,float z,float density,float grit)
        {
            float u=.87f*x+.43f*z,v=.87f*z-.43f*x;
            int i=(int)MathF.Floor(u),j=(int)MathF.Floor(v);
            float chance=Hash(i,j)+.5f;
            float strength=S(chance*.76f,chance*.76f+.24f,density);
            if(strength<=0)return ground;
            float a=u-i-.5f-.39f*Hash(j+8,i);
            float b=v-j-.5f-.36f*Hash(i-6,j);
            float angle=Hash(i+11,j)*1.6f;
            float across=Math.Abs(a+angle*b);
            float along=Math.Abs(b-angle*a);
            float r=.153f+.124f*Hash(j,i+3);
            float bevel=Math.Max(across+.4f*along,.39f*across+1.49f*along);
            float chip=Math.Abs(a-.139f)+1.4f*Math.Abs(b+angle*.16f)-.054f+.159f*Hash(j,i+17);
            float h=Math.Min(bevel-r,chip)+.024f*grit;
            if(h>.063f)return ground;
            float light=1+.64f*(a-b)+.29f*grit+.18f*Arc(h,-.038f,.032f);
            var slate=new Dye(118,134,115).Shade(light);
            return ground.Shade(1-.24f*strength*S(.063f,-.008f,h))
                .Mix(slate,.78f*strength*S(.021f,-.037f,h));
        }

        // Broken paving on the two inclines by the EXP shrine. Work in a
        // frame along each trail, with a damp seam and a sunlit bevel on
        // each slab. The oldest stones disappear under the grass at the ends.
        static Dye StepsToPool(Dye ground,Dye mineral,float u,float v,float trail,float wear,float grit)
        {
            if(Math.Abs(u)>2.1f || Math.Abs(v)>2.2f)return ground;
            float row=v*1.6f+.13f*u+.06f*wear;
            int j=(int)MathF.Floor(row);
            float col=u*.97f+Hash(j,3)+.09f*v;
            int i=(int)MathF.Floor(col);
            float intact=S(2.06f,.76f,Math.Abs(u)+.5f*wear)*S(2.19f,.92f,Math.Abs(v))
                *S(.09f,-.57f,trail)*S(-.41f,-.07f,Hash(i,j+21));
            if(intact<=0)return ground;
            float a=col-i-.5f,b=row-j-.5f;
            float cut=Math.Max(Math.Max(Math.Abs(a),Math.Abs(b)),.66f*(Math.Abs(a)+Math.Abs(b)));
            float h=cut-.45f+.07f*wear+.036f*grit;
            var slab=mineral.Mix(new Dye(180,167,128),.34f)
                .Shade(1+.22f*Hash(i+8,j)+.21f*Arc(h,-.075f,.058f)-.15f*b);
            return ground.Shade(1-.24f*intact*S(.096f,-.043f,h))
                .Mix(slab,.78f*intact*S(.035f,-.061f,h));
        }

        // Three fallen petals at varied angles in each selected pocket.
        // Keep the centre of the trail clear of high-contrast flecks.
        static Dye Blossom(Dye ground,float x,float z,float strength)
        {
            float u=.74f*x-.57f*z,v=.57f*x+.74f*z;
            int i=(int)MathF.Floor(u),j=(int)MathF.Floor(v);
            if(strength<.5f+Hash(i,j))return ground;
            float a=u-i-.5f,b=v-j-.5f;
            for(int k=0;k<3;k++)
            {
                float p=a-.65f*Hash(i+3*k,j-1),q=b-.65f*Hash(i,j+5+k);
                float angle=Hash(i-2*k,j+7)*2.6f;
                float distance=Math.Abs(p+angle*q)+.48f*Math.Abs(q-angle*p);
                var colour=new Dye(247,151,90).Mix(new Dye(255,230,167),S(-.078f,.044f,q));
                ground=ground.Mix(colour,.9f*S(.083f,.028f,distance));
            }
            return ground;
        }

        // Plant the same slant of leaves in a clump, letting the outer
        // shoots fan out. The root darkens the turf below the lit tips.
        static Dye Tuft(Dye ground,float x,float z,float density,float drift,float grit)
        {
            float u=.87f*x+.69f*z,v=.87f*z-.69f*x;
            int i=(int)MathF.Floor(u),j=(int)MathF.Floor(v);
            float seed=Hash(i,j);
            float cover=S(.03f,.32f,density+.72f*seed-.42f);
            if(cover<=0)return ground;
            float a=u-i-.50f-.41f*Hash(i+8,j),b=v-j-.35f-.36f*Hash(i,j+21);
            float lean=drift*.48f+.36f*seed;
            float root=a-lean*b;
            float h=b+.076f-.36f*root*root+.035f*grit;
            if(h<-.08f||h>.45f||Math.Abs(a)>.42f)return ground;
            float baseShade=S(.31f,.021f,Math.Abs(root)+1.4f*Math.Abs(b));
            float leaf=0;
            for(int k=-2;k<=2;k++)
            {
                float width=.044f+.014f*Hash(i+11*k,j);
                float t=h/(.33f-.037f*Math.Abs(k)+.19f*Hash(i+4*j,k));
                float curl=root-k*(.035f+.079f*t*t)-.051f*t*(1-t);
                float part=S(width+.022f,.005f,Math.Abs(curl)+width*t*t);
                leaf=Math.Max(leaf,part*(1-.12f*Math.Abs(k)));
            }
            float blade=leaf*S(.018f,.16f,h)*S(.41f,.30f,h)*S(.42f,.27f,Math.Abs(a));
            var tip=new Dye(130,192,109).Mix(new Dye(213,190,88),S(-.33f,.34f,drift+seed));
            return ground.Shade(1-cover*(.209f*baseShade+.07f*leaf))
                .Mix(tip,cover*blade*(.27f+.67f*h));
        }

        // Little terraces of submerged, fractured stone. The warped
        // nearest-two distances describe both the faces and their gaps.
        static Dye Shallows(Dye water,Dye light,float x,float z,float deep,float edge,float grit,float warp)
        {
            float visible=.77f*S(.98f,.25f,deep)*S(-.41f,.25f,edge-.21f*grit);
            if(visible<=0)return water;
            float u=(.81f*x-.53f*z)*1.53f+.32f*edge-.27f*warp;
            float v=(.53f*x+.81f*z)*2.1f+.79f*warp+.15f*grit;
            int a=(int)MathF.Floor(u),b=(int)MathF.Floor(v);
            float d=8,second=8,tone=0;
            for(int i=a-1;i<=a+1;i++)
            for(int j=b-1;j<=b+1;j++)
            {
                float p=u-i-.5f-.76f*Hash(i,j),q=v-j-.5f-.76f*Hash(j+8,i);
                float dist=p*p+q*q;
                if(dist<d)
                {
                    second=d;d=dist;
                    tone=.41f*Hash(i-17,j+3)-.19f*q+.17f*p;
                }
                else if(dist<second)second=dist;
            }
            float cut=second-d+.048f*grit;
            float shadow=S(.16f,.018f,cut),bevel=Arc(cut,.195f,.081f);
            float caustic=S(.16f,.018f,Math.Abs(cut-.31f))*
                S(.17f,.38f,Fold(.61f*x+1.97f*z+.33f*edge+warp));
            return water.Shade(1+visible*(tone-.21f*shadow-.13f*d))
                .Mix(light,visible*(.25f*bevel+.39f*caustic));
        }

        // Tapered sea grass rooted beside submerged shelves. The five
        // ribbons share the current but have individual height and curl.
        static Dye Kelp(Dye bed,float x,float z,float shore,float edge,float grit,float warp,bool vault)
        {
            float cover=S(-.31f,-.79f,shore)*S(-2.39f,-1.45f,shore);
            if(cover<=0)return bed;
            // Stagger the shoots and rotate each fan to follow the local
            // curl. Only dense patches grow the small round lily pads.
            float u=(.75f*x+.66f*z)*.82f+.046f*grit+.29f*edge;
            float v=(.75f*z-.66f*x)*.68f+.19f*warp;
            int b=(int)MathF.Floor(v);
            u+=Hash(31,b);
            int a=(int)MathF.Floor(u);
            float seed=Hash(a,b);
            if(seed<-.09f)return bed;
            float px=u-a-.50f-.27f*Hash(a,23-b);
            float py=v-b-.44f-.28f*Hash(b,a+3);
            float heading=Hash(a-4,b+7)*2.65f+.45f*warp;
            float sn=MathF.Sin(heading),cs=MathF.Cos(heading);
            float along=py*cs-px*sn,side=px*cs+py*sn;
            if(!vault && seed>.25f)
                return WaterLily(bed,side,along,cover,seed);
            float t=(along+.22f)*(1.51f+1.6f*seed);
            if(t<=0||t>=1)return bed;
            float across=side+(.10f+.25f*warp)*t-.32f*t*(1-t);
            float dark=0,light=0;
            for(int i=-2;i<=2;i++)
            {
                float h=t*(1+.29f*Math.Abs(i)+.51f*Hash(a+i,b));
                if(h>=1)continue;
                float width=.020f+.033f*(1-h*h);
                float mid=across-i*t*(.21f+.028f*i)+.075f*edge*h;
                float blade=S(.028f,-.01f,Math.Abs(mid)-width);
                dark=Math.Max(dark,blade);
                light=Math.Max(light,S(.024f,.007f,Math.Abs(mid+.43f*width))*blade);
            }
            var reed=vault?new Dye(67,154,176):new Dye(111,182,106);
            return bed.Shade(1-cover*dark*.47f).Mix(reed,cover*(.45f*light+.39f*dark*t));
        }

        static Dye WaterLily(Dye bed,float x,float y,float cover,float seed)
        {
            for(int i=0;i<3;i++)
            {
                float u=x+(i==2?.18f:i==1?-.115f:0);
                float v=y+(i==2?-.11f:i==1?.16f:0);
                float r=i==2?.091f:i==1?.107f:.152f;
                float ring=MathF.Sqrt(u*u+v*v);
                if(ring>r+.051f)continue;
                float notch=S(-.012f,.026f,Math.Abs(u-.22f*v)+.31f*v);
                float mask=S(r+.015f,r-.012f,ring)*notch;
                var pad=new Dye(33,101,77).Mix(new Dye(154,185,69),
                    Clip(.35f+.48f*v/r+.47f*Arc(ring,r-.025f,.021f)));
                bed=bed.Shade(1-.32f*S(r+.055f,r,ring)*cover).Mix(pad,.85f*mask*cover);
                if(i==0 && seed>.36f)
                {
                    float petal=Math.Min(Math.Abs(u),Math.Min(Math.Abs(v),Math.Abs(v+u)));
                    float bloom=S(.105f,.038f,ring)*S(.05f,.012f,petal);
                    var pink=new Dye(253,217,208).Mix(new Dye(213,105,126),S(.04f,0,ring));
                    bed=bed.Mix(pink,bloom*cover);
                }
            }
            return bed;
        }

        // Paint the bed through the shallows. Alpha also encodes a narrow
        // marginal band where the vertex-driven swells break into ripples.
        Dye Pool(Dye bank,float x,float z,float a,float b,float shore,float edge,
            float warp,float slow,float macro,float grit,bool grotto,out float water)
        {
            float wet=S(.18f,-.22f,shore);
            float deep=S(.15f,-2.61f,shore);
            water=wet*(.66f+.34f*S(-.08f,-1.7f,shore));
            var marble=Tile(1,1,b*.79f+a*.54f,a*.73f-b*.42f);
            var stream=grotto
                ? new Dye(85,163,187).Mix(new Dye(21,46,87),deep)
                : new Dye(73,186,154).Mix(new Dye(8,67,81),deep);
            stream=stream.Mix(marble.Tint(.29f,.77f,.8f),.34f*(1-deep));
            float veins=Noise((x+.38f*z)*1.36f+warp,z*3.03f+edge*.29f);
            float u=Fold(2.49f*z+.42f*x+2.6f*warp+.34f*edge);
            float v=Fold(1.48f*x-1.11f*z+1.47f*macro+.63f*veins);
            float caustic=S(.201f,.017f,Math.Min(u,v))*S(.13f,.64f,Math.Max(u,v));
            float ripple=S(.22f,.054f,u)*S(.03f,.32f,veins+.39f*macro);
            float streak=S(.15f,.02f,Math.Abs(shore+.61f+warp*.46f))*S(-.05f,.32f,veins);
            float light=.25f*slow+.21f*macro+.17f*veins+.049f*(v-u);
            var lightFoam=grotto?new Dye(161,208,250):new Dye(149,241,199);
            // Broken submerged ledges follow the existing depth field. Do
            // not move the shoreline or alter the animation mask in alpha.
            float shelf=shore+.28f*macro+.08f*grit;
            float step=Arc(shelf,-1.27f,.116f)*S(-.22f,.13f,veins+.19f*edge);
            stream=stream.Shade(1+light-.18f*step).Mix(lightFoam,
                .17f*Arc(shelf,-1.12f,.09f)*S(-.24f,.14f,veins)+
                .17f*caustic*(1-deep)+.28f*ripple+.32f*streak);
            // The fan of refracted light reaches over the rock shelf
            // and breaks into darker, separated pockets in deep water.
            float beam=Fold((grotto?x-z*.31f:z+x*.35f)*.51f+.24f*macro+.11f*veins);
            float shaft=S(.43f,.052f,beam)*S(.16f,.77f,deep+.28f*macro);
            float facets=Fold(u-.62f*v+.28f*veins);
            float reef=Arc(facets,.12f,.043f)*S(.78f,.24f,deep)*S(.06f,.43f,v);
            var shallow=grotto?new Dye(88,174,208):new Dye(63,193,166);
            stream=stream.Mix(shallow,Clip(.29f*shaft+.25f*reef))
                .Mix(lightFoam,Clip(.19f*reef+.19f*shaft*caustic));
            stream=Shallows(stream,lightFoam,x,z,deep,edge,grit,warp);
            // Break the deeper water into long blue pockets and narrow
            // silver ribbons. A softer second shelf recedes into the pit.
            float current=shore+.28f*macro+.39f*veins+.07f*grit;
            float shoal=S(-2.01f,-1.69f,current);
            float shelfLight=Arc(current,-1.68f,.13f)*S(-.23f,.23f,edge);
            float ray=Arc(u,.21f,.102f)*S(.12f,.58f,beam)*S(.09f,.31f,edge);
            stream=stream.Shade(1-.17f*(1-shoal)+.17f*deep*shaft)
                .Mix(shallow,.27f*shoal*deep+.41f*shelfLight)
                .Mix(lightFoam,.18f*ray+.23f*caustic*shaft);
            stream=Kelp(stream,x,z,shore,edge,grit,warp,grotto);
            float reflected=Reflection(x+.087f*veins+.061f*warp,z+.096f*macro+.08f*grit);
            var bankInk=grotto?new Dye(33,50,82):new Dye(17,61,57);
            stream=stream.Mix(bankInk,Clip(1.57f*reflected*(1-.58f*caustic)));
            float wash=S(.95f,.029f,shore);
            float lip=S(.25f,.07f,Math.Abs(shore-.18f))*S(-.21f,.27f,macro+edge);
            float lace=Arc(shore,-.106f,.11f)*S(-.22f,.36f,grit+macro+veins);
            bank=bank.Mix(grotto?new Dye(86,109,128):new Dye(136,169,114),wash*.65f)
                .Shade(1-.23f*lip+.12f*Arc(shore,.36f,.063f));
            return bank.Mix(stream,wet).Mix(lightFoam,.8f*lace);
        }

        // Clusters of fallen leaves have a broad folded side and a narrow
        // shadow under the spine. Density follows the edge of each grove.
        static Dye Litter(Dye turf,float x,float z,float density,float wing,float grit,float macro)
        {
            float a=(.92f*x-.38f*z)*1.22f,b=(.38f*x+.92f*z)*1.22f;
            int i=(int)MathF.Floor(a),j=(int)MathF.Floor(b);
            float chance=Hash(i,j);
            if(chance>density-.41f)return turf;
            var warm=new Dye(214,139,56).Mix(new Dye(236,199,129),.5f+chance);
            var cold=new Dye(79,142,107).Mix(new Dye(190,201,146),.5f+chance);
            var pigment=cold.Mix(warm,Clip(.45f+.49f*wing+.54f*macro+.3f*grit));
            for(int k=0;k<3;k++)
            {
                float seed=Hash(i,k-j),p=a-i-.5f-.64f*seed,q=b-j-.5f-.63f*Hash(i+k+1,j);
                float rot=Hash(j+k,i+5)*2.7f;
                float u=p+rot*q,v=q-rot*p;
                float size=(.176f+.077f*seed)*(1+.44f*Math.Abs(rot));
                float curl=v+.077f*u+.23f*u*u;
                float rim=Math.Abs(u)+1.85f*Math.Abs(curl)-size+.017f*grit;
                if(rim>.083f)continue;
                float shade=S(.068f,.006f,rim);
                float leaf=S(.012f,-.032f,rim)*density;
                var face=pigment.Shade(.91f+.19f*S(0,.026f,curl)-.14f*S(0,-.013f,curl)+.13f*Arc(v,0,.016f));
                turf=turf.Shade(1-.28f*shade*density).Mix(face,leaf*.90f);
            }
            return turf;
        }

        Dye Paint(float x,float z,Field f,out float water)
        {
            float slow=Noise(.114f*x+.4f,.114f*z);
            float macro=Noise(.26f*x,.26f*z);
            float grit=Noise(x*7.4f,z*7.4f);
            float edge=Noise(x*.98f,z*.98f)+.53f*Noise(z*3.1f,x*3.1f)+grit*.21f;
            float warp=.26f*Noise(.61f*x,.61f*z)+.46f*macro;
            float a=(x+warp)*.163f,b=(z-warp)*.163f;
            var meadow=Tile(0,1,a*.91f+b*.36f,a*-.36f+b*.91f);
            var leaves=Tile(1,0,b*.43f+a*.91f,b*.91f-a*.43f);
            float grove=Clip(.16f+f.Green*.92f+.57f*slow+.19f*edge);
            float weather=edge+.0033f*(meadow.G-115f);
            var grass=meadow.Tint(.95f,.9f,.8f).Mix(new Dye(78,121,67),.49f);
            var woodland=leaves.Mix(new Dye(34,84,66),.34f);
            grass=grass.Mix(woodland,grove*.79f);
            // Follow JadeWild.Region on the ground, feathering across the
            // lane axes. Keep all four choices close in value so the same
            // player marker remains readable on either side.
            float east=S(-3f,3f,x-z),northWeight=S(-3f,3f,x+z);
            var westBank=new Dye(21,117,105).Mix(new Dye(148,114,49),northWeight);
            var eastBank=new Dye(130,152,52).Mix(new Dye(55,83,136),northWeight);
            grass=grass.Mix(westBank.Mix(eastBank,east),.32f+.22f*grove);
            float striae=Noise(1.28f*x+.64f*z,.52f*x-.92f*z+macro);
            float light=1+.29f*slow+.26f*macro+.095f*edge+.114f*striae;
            float glade=S(.03f,.57f,macro+weather*.42f);
            // Warm the sunlit tips while keeping the forest floor cooler.
            float fleck=S(.08f,.51f,edge+.3f*grit)*grove;
            grass=grass.Shade(light).Mix(new Dye(175,193,105),glade*.29f+.12f*fleck);
            // Reflection across the team axis leaves x-z unchanged. The
            // material belongs to the wing of the map, never to the team.
            float wing=S(7,28,x-z)-S(7,28,z-x);
            float trail=f.Trail+weather*.63f+macro*.33f;
            float path=S(.51f,-.53f,trail);
            var soil=Tile(0,0,b*.57f-a*.36f,b*.36f+a*.57f);
            var moss=soil.Tint(.86f,1.02f,.95f).Mix(new Dye(119,138,103),.48f);
            moss=moss.Mix(new Dye(67,119,107),grove*.42f);
            float wear=S(-.13f,-1.56f,trail+.29f*edge);
            var clay=soil.Tint(1.13f,1.06f,.92f).Mix(new Dye(192,148,88),.68f);
            clay=clay.Mix(new Dye(195,184,139),.32f*glade+.23f*f.Sand);
            moss=moss.Mix(clay,(.79f*wear+.11f*f.Sand)*S(-.01f,.75f,f.Cliff));
            // Broad brush marks on the actual trail, flecks only at the banks.
            float foot=1+.18f*slow+.16f*macro+.047f*grit*(1-wear)+.071f*striae;
            var trailTint=new Dye(192,114,80).Mix(new Dye(222,145,98),east);
            moss=moss.Mix(trailTint,.39f*wear);
            float turf=S(.51f,.041f,Math.Abs(trail-.11f))*S(-.34f,.01f,edge);
            var result=grass.Mix(moss.Shade(foot),path*.87f+.12f*f.Sand);
            float root=f.Cliff+.24f*edge+.09f*grit;
            float lichen=S(.42f,.11f,Math.Abs(root-.5f))*S(.05f,.39f,edge+.31f*macro);
            result=result.Mix(new Dye(143,171,89),.47f*lichen)
                .Shade(1-.14f*turf-.19f*S(.64f,-.05f,root));

            var quartz=Tile(1,1,a*.22f+b*.17f+.3f,b*.22f-a*.17f+.4f);
            var mineral=quartz.Tint(1.04f,.94f,.75f).Mix(new Dye(124,149,134),.68f);
            float vein=Arc(macro+.32f*edge,.14f,.041f);
            mineral=mineral.Shade(.965f+slow*.205f+macro*.138f+.039f*edge+.065f*vein);
            if(trail<.64f)
            {
                var shale=Tile(1,1,a*1.12f-b*.51f,b*1.12f+a*.51f);
                float exposed=S(.175f,.53f,edge+grit*.33f+.28f*macro)*path*(1-.74f*wear);
                result=result.Mix(shale.Tint(.71f,.82f,.76f),exposed*.67f);
            }

            float road=f.Road+.72f*weather+.57f*macro;
            // Sun-dried clay has its own direction of wear. Keep grit
            // sparse along the centre, with a crumbled edge under grass.
            if(trail<.57f)
            {
                float dry=Noise(2.5f*x+1.8f*z,6.7f*z-4.9f*x+.45f*edge);
                float sand=S(.26f,.49f,dry+grit*.49f);
                float rut=S(.15f,.031f,Math.Abs(trail+.42f+.18f*dry));
                result=result.Shade(1+path*(.15f*dry+.099f*grit-.15f*rut+.052f*sand))
                    .Mix(new Dye(230,194,139),path*sand*.28f);
            }
            float tuft=S(-.47f,.33f,trail)*S(-.97f,.28f,road)*
                S(-.34f,.23f,edge+.54f*slow+.49f*grove);
            if(tuft>0)result=Tuft(result,x,z,tuft,macro+striae,grit);
            float scatter=S(1.43f,.38f,Math.Abs(Math.Min(road,trail)))*S(-.41f,.35f,edge+macro);
            if(scatter>0)result=Scree(result,x,z,scatter*.73f,grit);
            if(z-x>16f && Math.Abs(x+z)<30f)
            {
                // Fold both approaches to one drawing. These are paint
                // coordinates only, with no change to the path or water mask.
                float west=Math.Min(x,-z),north=Math.Min(z,-x);
                float dx=west+18.28f,dz=north-9.16f;
                result=StepsToPool(result,mineral,.77f*dx-.64f*dz,.64f*dx+.77f*dz,trail,edge,grit);
                dx=west+19.81f;dz=north-18.86f;
                result=StepsToPool(result,mineral,.36f*dx+.93f*dz,.93f*dx-.36f*dz,trail,edge,grit);
                float drift=S(5.8f,1.8f,Math.Abs(west+23f))*S(7.6f,2f,Math.Abs(north))
                    *S(-1.36f,-.38f,trail)*S(2.55f,.52f,root);
                if(drift>0)result=Blossom(result,west,north,drift);
            }
            result=Footway(result,mineral,x,z,trail,edge,grit,f.Cliff);
            float driftLeaves=S(3.01f,.03f,root)*S(-.67f,.41f,trail)*S(-.09f,.64f,road)
                *S(-.54f,.41f,macro+grove*.5f+.31f*weather);
            if(driftLeaves>.08f)result=Litter(result,x,z,driftLeaves,northWeight,grit,macro);
            if(f.Camp>=0)result=Ruins(places[f.Camp],x,z,result,mineral,edge,macro);

            if(road<1.46f)
            {
                float slab=S(.42f,-.97f,road);
                float fringe=S(1.28f,-.51f,road);
                float wash=Clip(.33f+macro*.41f+.17f*weather+.18f*slow);
                var paving=Paving(f,mineral,edge,grit,macro,wing);
                if(Math.Abs(x)<4.4f && Math.Abs(z)<4.4f && f.CourseMask>.95f)
                    paving=MidMosaic(paving,x,z,edge,grit);
                // Turf grows into weathered cuts, strongest beside tree roots.
                float mossEdge=S(-2.01f,-.42f,road)*S(-.31f,.42f,weather+.36f*grove);
                paving=paving.Mix(grass,.37f*mossEdge);
                var oxide=new Dye(128,142,88).Mix(new Dye(96,128,95),wash);
                float grassLine=S(.64f,.05f,Math.Abs(road-.03f))*S(-.17f,.26f,weather);
                result=result.Mix(oxide,(.32f+.22f*glade)*fringe).Mix(paving,slab);
                result=result.Shade(1-.105f*grassLine);
            }
            // One side of the ridge carries iron-rich dust and leaf gold,
            // the other has wet, blue-green limestone. Let the road and
            // water read through both transitions, without touching alpha.
            float bank=z-x+2.6f*slow+.9f*macro;
            float district=S(-1.06f,.34f,road)*S(-.8f,1.34f,f.Lake);
            float copper=S(3.2f,14f,bank)*district;
            float fern=S(3.2f,14f,-bank)*district;
            float stone=S(2.4f,.42f,root)*(.63f+.24f*macro);
            result=result.Tint(1+.19f*copper-.15f*fern,1-.056f*copper+.038f*fern,
                1-.17f*copper+.141f*fern);
            result=result.Mix(new Dye(158,76,51),stone*copper*.57f)
                .Mix(new Dye(31,111,92),stone*fern*.53f);

            // The broken double key is inlaid along the imperial causeway.
            // Ruined steps alternate at each bend. Chips expose the pavers.
            float run=Math.Abs(x+z)*.707107f;
            float cross=Math.Abs(x-z)*.707107f;
            if(run>4f && run<27f && cross>.62f && cross<1.88f && road<0)
            {
                float ux=Fold(run*.71f);
                float vy=(cross-1.23f)*1.84f;
                float key=Math.Abs(ux-.5f)+Math.Abs(vy)*.55f;
                float spine=Math.Min(Math.Abs(key-.374f),Math.Abs(Math.Abs(vy)-.797f));
                float lost=S(.65f,-.19f,macro+.34f*edge-.27f*grit);
                float preserve=S(4f,6f,run)*S(27f,23f,run)*S(0,-.52f,road)*lost;
                var enamel=new Dye(75,115,107).Mix(new Dye(237,194,106),S(.1f,.039f,spine));
                result=result.Mix(enamel,preserve*.87f*S(.175f,.093f,spine))
                    .Shade(1-.17f*preserve*Arc(spine,.144f,.033f));
            }

            if(f.Fountain>=0 && f.Well<.6f)
                result=Fountain(places[f.Fountain],x,z,result,edge);
            if(f.Tower>=0)result=Court(places[f.Tower],x,z,result,mineral,edge);

            float shore=f.Lake+.37f*edge+.41f*macro;
            water=0;
            if(shore<1.48f)
                result=Pool(result,x,z,a,b,shore,edge,warp,slow,macro,grit,f.Grotto,out water);
            return result.Tint(1-1.15f*f.Shadow,1-f.Shadow,1-.67f*f.Shadow);
        }

        // Called after Bake. The inner mesh pitch is five atlas intervals,
        // so shared chunk edges address exactly the same material samples.
        internal float MineralMask(float x,float z)
        {
            if(Math.Abs(x)>Reach || Math.Abs(z)>Reach)return 0;
            int i=(int)MathF.Round((x+Reach)*(Steps/(2*Reach)));
            int j=(int)MathF.Round((z+Reach)*(Steps/(2*Reach)));
            var f=atlas[j*Side+i];
            return Math.Max(S(.41f,-.89f,f.Road),.29f*S(.34f,-.52f,f.Trail));
        }

        internal byte[] Bake(int resolution)
        {
            for(int j=0;j<Side;j++)
            for(int i=0;i<Side;i++)
                atlas[j*Side+i]=Measure((i*2f/Steps-1)*Reach,(j*2f/Steps-1)*Reach);

            var softened=Penumbra();
            var result=new byte[resolution*resolution*4];
            // Only plain arrays and deterministic math in workers. Asset
            // import, scene writes and texture upload stay on the main thread.
            System.Threading.Tasks.Parallel.For(0,resolution,
                new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=3}, j=>
            {
                float v=(j+.5f)*Steps/resolution,z=(v*2/Steps-1)*Reach;
                int iy=(int)v;
                for(int i=0;i<resolution;i++)
                {
                    float u=(i+.5f)*Steps/resolution,x=(u*2/Steps-1)*Reach;
                    int k=(int)u+iy*Side;
                    var field=Field.Blend(Field.Blend(atlas[k],atlas[k+1],u-(int)u),
                        Field.Blend(atlas[k+Side],atlas[k+Side+1],u-(int)u),v-iy);
                    var ink=Paint(x,z,field,out float wet);
                    float cast=Occlusion(softened,x,z);
                    ink=ink.Tint(1-1.10f*cast,1-cast,1-.63f*cast);
                    int at=(j*resolution+i)*4;
                    result[at]=(byte)(Clip(ink.R/255)*255+.5f);
                    result[at+1]=(byte)(Clip(ink.G/255)*255+.5f);
                    result[at+2]=(byte)(Clip(ink.B/255)*255+.5f);
                    result[at+3]=(byte)(wet*255+.5f);
                }
            });
            return result;
        }
    }
}
