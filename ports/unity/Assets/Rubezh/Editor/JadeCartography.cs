// The editor bakes the traversable surface once. A single opaque texture
// replaces the stacked trail ribbons, discs and alpha-overdraw at junctions.
using System;
using System.Collections.Generic;

namespace Rubezh.EditorTools
{
    internal sealed class JadeCartography
    {
        internal const float Reach = 32f;
        const int Steps = 512;
        const int Side = Steps + 1;
        readonly Field[] atlas = new Field[Side*Side];
        readonly List<Ridge> lines = new List<Ridge>();
        readonly List<Island> places = new List<Island>();

        struct Ridge { internal float X,Z,U,V,Inverse,Half; internal bool Road; }
        internal enum Kind { Bed, Brush, Post, Clearing, Spring, Grotto, Well }
        struct Island { internal Kind Kind; internal float X,Z,Radius; }
        struct Field
        {
            internal float Road, Trail, Green, Shadow, Lake, Sand;
            internal static Field Blend(Field a,Field b,float t) => new Field {
                Road=Lerp(a.Road,b.Road,t), Trail=Lerp(a.Trail,b.Trail,t),
                Green=Lerp(a.Green,b.Green,t), Shadow=Lerp(a.Shadow,b.Shadow,t),
                Lake=Lerp(a.Lake,b.Lake,t), Sand=Lerp(a.Sand,b.Sand,t) };
        }
        // Work in the same painter's palette as the saved source swatches.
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
            if(u*u+v*v<.001f || width<=0)throw new ArgumentException("Degenerate terrain path");
            lines.Add(new Ridge {X=x,Z=z,U=u,V=v,Inverse=1/(u*u+v*v),Half=width*.5f,Road=road});
        }
        internal void Place(Kind kind,float x,float z,float r)
        {
            if(!(r>0))throw new ArgumentException("Invalid terrain radius");
            places.Add(new Island {Kind=kind,X=x,Z=z,Radius=r});
        }
        static float Clip(float x) => x<0?0:x>1?1:x;
        static float Lerp(float a,float b,float t) => a+(b-a)*t;
        static float Ease(float v) => v*v*(3-2*v);
        static float S(float a,float b,float v) => Ease(Clip((v-a)/(b-a)));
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
        Field Measure(float x,float z)
        {
            float road=16,trail=16,shadow=0,grove=0,pond=12,sand=0;
            for(int i=0;i<lines.Count;i++)
            {
                var l=lines[i];
                float a=x-l.X,b=z-l.Z;
                float t=Clip((a*l.U+b*l.V)*l.Inverse);
                a-=l.U*t;b-=l.V*t;
                float offset=MathF.Sqrt(a*a+b*b)-l.Half;
                if(l.Road)road=Math.Min(road,offset);
                else trail=Math.Min(trail,offset);
            }
            for(int i=0;i<places.Count;i++)
            {
                var p=places[i];
                float a=x-p.X,b=z-p.Z,d=MathF.Sqrt(a*a+b*b);
                float f=d-p.Radius;
                switch(p.Kind)
                {
                    case Kind.Clearing:
                        trail=Math.Min(trail,f);
                        sand=Math.Max(sand,S(.65f,-.75f,f));
                        break;
                    case Kind.Spring:
                    case Kind.Grotto:
                        // Two different broken crescents. Their flat shallows
                        // do not suggest a movement barrier across mid.
                        float u=(a-b)*.70710678f,v=(a+b)*.70710678f;
                        float dist=MathF.Sqrt(u*u*.89f+v*v*1.18f);
                        pond=Math.Min(pond,dist-p.Radius+.36f*MathF.Cos(v*1.45f+u*.42f));
                        sand=Math.Max(sand,S(1.3f,.15f,f));
                        break;
                    case Kind.Well:
                        road=Math.Min(road,f);
                        break;
                    case Kind.Post:
                        road=Math.Min(road,f-.21f);
                        shadow=Math.Max(shadow,.28f*S(.65f,-.35f,f));
                        break;
                    default:
                        bool rock=p.Kind==Kind.Bed;
                        grove=Math.Max(grove,S(rock?2.25f:1.25f,-.25f,f)*(rock?.86f:.66f));
                        shadow=Math.Max(shadow,(rock?.44f:.22f)*S(rock?1.1f:.7f,rock?-.14f:-.65f,f));
                        break;
                }
            }
            float edge=Math.Max(Math.Abs(x),Math.Abs(z));
            grove=Math.Max(grove,S(24.2f,27.8f,edge));
            shadow=Math.Max(shadow,S(25.5f,30.2f,edge)*.50f);
            return new Field {Road=road,Trail=trail,Green=grove,Shadow=shadow,Lake=pond,Sand=sand};
        }

        static float Fold(float v)
        {
            v-=2f*MathF.Floor(.5f*v);
            return 1f-Math.Abs(1f-v);
        }
        readonly byte[] source;
        readonly int size;
        internal JadeCartography(byte[] rgba,int extent)
        {
            if(extent<512||rgba.Length!=extent*extent*4)throw new ArgumentException("Missing paint samples");
            source=rgba;size=extent;
        }
        Dye Raw(int i) => new Dye(source[i],source[i+1],source[i+2]);
        // Mirror at a padded border to keep all four palette entries isolated
        // at every mip level. CPU baking removes atlas edges from the player.
        Dye Tile(int east,int north,float u,float v)
        {
            float x=(east*.5f+.009f+.482f*Fold(u))*size;
            float z=(north*.5f+.009f+.482f*Fold(v))*size;
            int i=(int)x,j=(int)z,k=(i+j*size)*4,h=k+4*size;
            return Raw(k).Mix(Raw(k+4),x-i).Mix(Raw(h).Mix(Raw(h+4),x-i),z-j);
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
                    var p=Field.Blend(Field.Blend(atlas[k],atlas[k+1],u-(int)u),
                        Field.Blend(atlas[k+Side],atlas[k+Side+1],u-(int)u),v-iy);
                    float macro=Noise(.152f*x+.4f,.152f*z);
                    float grit=Noise(x*7.4f,z*7.4f);
                    float edge=Noise(x*1.03f,z*1.03f)+.48f*Noise(z*4.3f,x*4.3f)+grit*.23f;
                    float warp=.29f*Noise(.64f*x,.64f*z)+.43f*macro;
                    float a=(x+warp)*.224f,b=(z+warp)*.224f;
                    var meadow=Tile(0,1,a*.91f+b*.36f,a*-.36f+b*.91f);
                    float q=Clip(.16f+p.Green+.54f*macro+.35f*edge);
                    var lawn=meadow.Tint(.94f,1.03f,.91f)
                        .Mix(Tile(1,0,b*.49f+a*.70f,b*.70f-a*.49f),q*.73f);
                    lawn=lawn.Mix(new Dye(123,178,90),Clip(.33f+macro*.43f+.19f*edge)).Shade(1.02f+macro*.38f);
                    float wear=edge+.0026f*(meadow.G-115f);
                    float tr=p.Trail+wear*.71f+macro*.42f;
                    float path=S(.38f,-.60f,tr);
                    var soil=Tile(0,0,b*.57f-a*.36f,b*.36f+a*.57f)
                        .Mix(new Dye(149,148,104),.36f).Shade(.93f+macro*.25f+.08f*grit);
                    // Cooler moss and broken shale where damp paths meet the woods.
                    var resultColor=lawn.Mix(soil,.79f*path+.14f*p.Sand);
                    if(tr<.55f)
                    {
                        var shale=Tile(1,1,a*1.53f-b*.62f,b*1.53f+a*.62f);
                        float exposed=S(.095f,.39f,edge+grit*.24f)*path;
                        resultColor=resultColor.Mix(shale.Tint(.86f,.90f,.76f),exposed*.73f);
                    }
                    float rd=p.Road+wear*.45f+macro*.18f;
                    float stone=S(.17f,-.35f,rd);
                    float border=S(.40f,-.20f,rd);
                    // Vary paving scale across each run so reflected tiles don't
                    // form a chain of identical diamonds down the middle.
                    float along=(x+z)*.134f,across=(z-x)*.141f;
                    float twist=.12f*Noise(.66f*along,.75f*across);
                    var flag=Tile(1,1,along+across*.17f+warp*.079f+twist,
                        across-along*.16f+.41f+warp*.05f-twist)
                        .Tint(1.05f,1,.89f).Mix(new Dye(185,184,155),.23f+.16f*macro);
                    float fade=S(.42f,-.94f,rd);
                    flag=flag.Shade(.73f+.235f*fade+.125f*macro);
                    // Exposed warm soil, a narrow weathered stone lip and
                    // grass bleeding into the low edges of the road.
                    resultColor=resultColor.Mix(soil.Shade(1.09f),.83f*border).Mix(flag,stone);
                    // Fragments of aged trim on the old road. Eclipse the trim at
                    // jungle entrances so every turnoff remains visually open.
                    if(rd>-.57f && rd<.28f)
                    {
                        float stamp=p.Road+.065f*edge+.032f*macro;
                        float strength=S(-.06f,.44f,p.Trail)*S(-.36f,-.04f,macro+edge*.35f);
                        float outer=S(.23f,.11f,Math.Abs(stamp+.16f));
                        float thread=S(.051f,.014f,Math.Abs(stamp+.265f));
                        float inset=S(.066f,.022f,Math.Abs(stamp+.052f));
                        resultColor=resultColor.Mix(new Dye(72,110,104),outer*strength*.66f)
                            .Mix(new Dye(238,207,137),thread*strength*.91f)
                            .Mix(new Dye(204,213,185),inset*strength*.78f);
                    }
                    float wet=p.Lake+.65f*edge+.53f*macro;
                    float pool=S(.12f,-.29f,wet);
                    if(wet<1f)
                    {
                        var marsh=new Dye(62,194,166).Mix(new Dye(19,86,122),S(.4f,-2.48f,wet));
                        var submerged=Tile(1,1,b*1.99f+a*.44f,a*1.59f-b*.82f);
                        marsh=marsh.Mix(submerged.Tint(.60f,1.1f,.97f),.39f*S(-2.1f,-.1f,wet));
                        float veins=Noise((x+z)*1.26f,z*3.15f);
                        marsh=marsh.Shade(1+macro*.19f+veins*.18f)
                            .Mix(new Dye(163,237,210),.62f*S(.24f,.55f,veins-wet*.014f));
                        resultColor=resultColor.Mix(soil.Tint(1.10f,1.2f,1.24f),S(.82f,.02f,wet)*.73f)
                            .Mix(marsh,pool)
                            .Mix(new Dye(210,245,209),.64f*S(.13f,.035f,Math.Abs(wet+.08f))*S(-.32f,.25f,grit));
                    }
                    float dark=p.Shadow;
                    resultColor=resultColor.Tint(1-1.15f*dark,1-dark,.999f-.74f*dark);
                    int at=(j*resolution+i)*4;
                    result[at]=(byte)(Clip(resultColor.R/255)*255+.5f);
                    result[at+1]=(byte)(Clip(resultColor.G/255)*255+.5f);
                    result[at+2]=(byte)(Clip(resultColor.B/255)*255+.5f);
                    result[at+3]=(byte)(pool*255+.5f);
                }
            });
            return result;
        }
    }
}
