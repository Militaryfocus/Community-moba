// Editor-only field painter. A single UV lookup replaces all layer blending,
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
        struct Island { internal Kind Kind; internal float X,Z,Radius,Depth,U,V; }
        struct Field
        {
            internal float Road, Trail, Green, Shadow, Lake, Sand, Along, Bank, CourseMask, Well;
            internal int Tower,Camp;
            internal static Field Blend(Field a,Field b,float t) => new Field {
                Road=Lerp(a.Road,b.Road,t), Trail=Lerp(a.Trail,b.Trail,t),
                Green=Lerp(a.Green,b.Green,t), Shadow=Lerp(a.Shadow,b.Shadow,t),
                Along=Lerp(a.Along,b.Along,t), Bank=Lerp(a.Bank,b.Bank,t),
                CourseMask=Lerp(a.CourseMask,b.CourseMask,t),
                Lake=Lerp(a.Lake,b.Lake,t), Sand=Lerp(a.Sand,b.Sand,t),
                Well=Lerp(a.Well,b.Well,t), Tower=t<.5f?a.Tower:b.Tower,
                Camp=t<.5f?a.Camp:b.Camp };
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
            var f=new Field {Road=16,Trail=16,Lake=16,Well=16,Tower=-1,Camp=-1};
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
                        f.Lake=Math.Min(f.Lake,shore);
                        f.Sand=Math.Max(f.Sand,S(1.05f,.1f,shore));
                        break;
                    case Kind.Well:
                        f.Well=Math.Min(f.Well,edge);
                        f.Road=Math.Min(f.Road,edge-.58f);
                        break;
                    case Kind.Post:
                        if(d<tower){tower=d;f.Tower=i;}
                        f.Shadow=Math.Max(f.Shadow,.41f*S(.6f,-.26f,edge));
                        break;
                    case Kind.Brush:
                        // An elongated hiding place must not cast a circular
                        // spot on the exposed ground beside a narrow trail.
                        float brush=(Hypot(a/p.Radius,b/p.Depth)-1)*Math.Min(p.Radius,p.Depth);
                        f.Green=Math.Max(f.Green,.69f*S(1.48f,-.43f,brush));
                        f.Shadow=Math.Max(f.Shadow,.26f*S(.89f,-.33f,brush));
                        break;
                    default:
                        f.Green=Math.Max(f.Green,.97f*S(2.84f,-.21f,edge));
                        f.Shadow=Math.Max(f.Shadow,.48f*S(1.23f,-.11f,edge));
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
            float gap=Fold(angle*(12/MathF.PI)+.36f);
            float end=S(.23f,.72f,Math.Abs(MathF.Sin(angle))+.31f*wear);
            float wall=S(.055f,.14f,gap)*end*S(-.43f,.12f,wear+.33f*macro);
            float lip=r-.84f+.072f*wear-.052f*gap;
            float face=S(.012f,-.024f,lip)*S(-.30f,-.25f,lip);
            var stone=mineral.Mix(new Dye(83,122,116),.65f);
            float groove=Arc(lip,-.086f,.014f)*S(.14f,.22f,gap);
            float fleck=S(.13f,.08f,Math.Abs(lip+.19f)+.36f*(1-gap));
            stone=stone.Mix(new Dye(165,153,95),fleck*.73f);
            stone=stone.Shade(1-.24f*groove+.17f*Arc(lip,-.042f,.013f));
            float occlusion=S(.083f,-.08f,lip)*S(-.39f,-.31f,lip);
            ground=ground.Mix(new Dye(42,72,65),.74f*occlusion*wall);
            return ground.Mix(stone,.91f*face*wall);
        }

        // Wide courses, shallow steps and an occasional cracked corner. The
        // centre stays quiet to separate creeps and skill effects from the floor.
        static Dye Paving(Field f,Dye stone,float wear,float grit,float macro)
        {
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
            float depth=S(.072f,.016f,seam)*(.095f+.135f*age);
            float lips=S(.028f,.055f,seam)*S(.129f,.068f,seam)*.099f;
            float fault=Hash((int)MathF.Floor(offset/5.78f+.43f),f.Bank<0?-1:1);
            float cross=bank-1.55f+Fold(along*6.45f)*.069f+wear*.09f;
            float fissure=Arc(join+cross*(.81f+fault),2.36f,.019f)*S(.61f,.47f,Math.Abs(cross));
            fissure*=broken*S(-.31f,.04f,fault);
            float mortar=(depth-lips+.19f*fissure)*weathering;
            // Cut parallel inset channels in the shoulders, with a triangular
            // stop at the trail junctions. No unbroken outline around a lane.
            float mask=S(-.25f,.76f,f.Trail)*S(.075f,.54f,age)*S(.23f,.86f,stripe);
            float cut=Arc(edge,.04f,.035f)+Arc(edge,-.33f,.027f);
            float highlight=Arc(edge,.105f,.042f)+Arc(edge,-.246f,.027f);
            float relief=S(.058f,-.008f,edge)*S(-.32f,-.246f,edge);
            float point=S(.86f,.58f,stripe)*S(.32f,.19f,Math.Abs(edge+.08f)-stripe*.23f);
            float incise=mask*(.23f*cut-.11f*highlight+.074f*relief);
            float shade=1-(mortar+incise)*face-.046f*slab;
            stone=stone.Mix(new Dye(154,155,128),.29f*age+.19f*slab);
            stone=stone.Mix(new Dye(99,109,91),point*face*age*.44f);
            return stone.Shade(shade);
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
            float grove=Clip(.15f+f.Green*.92f+.57f*slow+.19f*edge);
            float weather=edge+.0023f*(meadow.G-115f);
            var grass=meadow.Tint(.94f,.87f,.82f).Mix(new Dye(87,122,75),.57f);
            var woodland=leaves.Mix(new Dye(36,83,70),.41f);
            grass=grass.Mix(woodland,grove*.76f);
            float light=1+.31f*slow+.19f*macro+.049f*edge;
            grass=grass.Shade(light).Mix(new Dye(142,162,94),.25f*S(.02f,.49f,macro+edge*.43f));
            float trail=f.Trail+weather*.68f+macro*.41f;
            float path=S(.73f,-.67f,trail);
            var soil=Tile(0,0,b*.57f-a*.36f,b*.36f+a*.57f);
            var moss=soil.Tint(.81f,.98f,.96f).Mix(new Dye(105,129,99),.63f);
            moss=moss.Mix(new Dye(76,125,108),grove*.41f);
            var result=grass.Mix(moss.Shade(1+.22f*slow+.16f*macro+.069f*grit),path*.84f+.15f*f.Sand);

            // The stone swatch supplies mineral grain only, not the geometry
            // of the courses. Large slabs pick up jade near their grass seams.
            var quartz=Tile(1,1,a*.22f+b*.17f+.3f,b*.22f-a*.17f+.4f);
            var mineral=quartz.Tint(1.04f,.94f,.75f).Mix(new Dye(128,142,120),.76f);
            mineral=mineral.Shade(.995f+slow*.15f+macro*.092f+.014f*edge);
            if(trail<.64f)
            {
                var shale=Tile(1,1,a*1.12f-b*.51f,b*1.12f+a*.51f);
                float exposed=S(.195f,.52f,edge+grit*.33f+.28f*macro)*path;
                result=result.Mix(shale.Tint(.72f,.81f,.69f),exposed*.56f);
            }
            if(f.Camp>=0)result=Ruins(places[f.Camp],x,z,result,mineral,edge,macro);
            float road=f.Road+.66f*weather+.51f*macro;
            if(road<1.46f)
            {
                float slab=S(.52f,-1.23f,road);
                float fringe=S(1.28f,-.46f,road);
                float wash=Clip(.33f+macro*.41f+.17f*weather+.18f*slow);
                var paving=Paving(f,mineral,edge,grit,macro);
                var oxide=new Dye(133,142,94).Mix(new Dye(113,131,101),wash);
                result=result.Mix(oxide,.47f*fringe).Mix(paving,slab);
            }
            if(f.Tower>=0)result=Court(places[f.Tower],x,z,result,mineral,edge);

            float shore=f.Lake+.37f*edge+.41f*macro;
            water=S(.18f,-.22f,shore);
            if(shore<1.48f)
            {
                var marble=Tile(1,1,b*.79f+a*.54f,a*.73f-b*.42f);
                var stream=new Dye(62,141,130).Mix(new Dye(23,66,79),S(.9f,-3.15f,shore));
                stream=stream.Mix(marble.Tint(.32f,.82f,.81f),.27f*S(-2.51f,-.1f,shore));
                float veins=Noise((x+.38f*z)*1.36f+warp,z*3.03f+edge*.29f);
                float current=Fold(3.14f*z+.41f*x+2.6f*warp+.41f*edge);
                float ripple=S(.22f,.054f,current)*S(.03f,.32f,veins+.39f*macro);
                stream=stream.Shade(1+.22f*slow+.15f*macro+.144f*veins)
                    .Mix(new Dye(123,202,178),.36f*S(.31f,.57f,veins+warp*.13f)+.28f*ripple);
                float foam=S(.11f,.031f,Math.Abs(shore+.116f))*S(-.15f,.33f,grit+macro);
                result=result.Mix(new Dye(111,145,112),S(1.05f,.015f,shore)*.68f)
                    .Mix(stream,water).Mix(new Dye(177,221,183),.61f*foam);
            }
            // A grounded penumbra is still present on devices where scene
            // shadows are disabled. Keep the shadowed green cooler than sun.
            return result.Tint(1-1.15f*f.Shadow,1-f.Shadow,1-.67f*f.Shadow);
        }

        internal byte[] Bake(int resolution)
        {
            for(int j=0;j<Side;j++)
            for(int i=0;i<Side;i++)
                atlas[j*Side+i]=Measure((i*2f/Steps-1)*Reach,(j*2f/Steps-1)*Reach);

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
