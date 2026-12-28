using System;
using static System.Math;

namespace Rubezh.EditorTools
{
    // One RGBA atlas baked when preparing the scene. All samples below use
    // top-left pixel coordinates. Storage follows Unity's bottom-up texture rows.
    internal static class JadeEnamel
    {
        private const int Width=1024, Height=512;
        private static double Clamp(double x) => Max(0,Min(1,x));
        private static byte Channel(double x) => (byte)(Clamp(x)*255+.5);
        private static double Lerp(double a,double b,double t) => a+(b-a)*t;
        private readonly struct Paint
        {
            private readonly double r,g,b,a;
            public Paint(int rgb,double opacity=1)
            {
                r=(rgb>>16)/255.0; g=((rgb>>8)&255)/255.0; b=(rgb&255)/255.0; a=opacity;
            }
            private Paint(double red,double green,double blue,double opacity)
            { r=red; g=green; b=blue; a=opacity; }
            public Paint Mix(Paint p,double t)
            {
                t=Clamp(t);
                return new Paint(Lerp(r,p.r,t),Lerp(g,p.g,t),Lerp(b,p.b,t),Lerp(a,p.a,t));
            }
            public Paint Light(double v) => new Paint(r*v,g*v,b*v,a);
            public void Write(byte[] data,int at,double alpha)
            {
                data[at]=Channel(r); data[at+1]=Channel(g);
                data[at+2]=Channel(b); data[at+3]=Channel(a*alpha);
            }
        }

        public static byte[] Bake()
        {
            var data=new byte[Width*Height*4];
            var ink=new Paint(0x061625,.96);
            var pearl=new Paint(0xfffce9);
            var sun=new Paint(0xffce73);
            var foam=new Paint(0x85fffc);
            for(int piece=0;piece<5;piece++)
            {
                var metal=piece==1?sun:piece==2?new Paint(0x8995ac):new Paint(0x72eddc);
                var edge=piece==1?new Paint(0xac5417):piece==2?new Paint(0x263344):new Paint(0x116375);
                for(int y=0;y<192;y++)
                for(int x=0;x<192;x++)
                {
                    double u=(x-95.5)/96,v=(y-95.5)/96,r=Sqrt(u*u+v*v);
                    if(r>1)continue;
                    double angle=Atan2(v,u), shine=Max(0,-v*.87-u*.48);
                    double lum=.59+.51*shine+.28*Cos(angle*4+.49)+.12*Cos(13*angle);
                    double minor=Min(Abs(u),Abs(v)),major=Max(Abs(u),Abs(v));
                    double spark=Abs(u+.39)+Abs(v+.85);
                    double gem=minor*.75+Abs(major-.911);
                    Paint paint=ink;
                    double alpha=Clamp((1-r)*96);
                    if(piece==2)
                    {
                        // Cool pewter, recessed ticks, no luminous jewels.
                        // The inner border leaves the recharge sweep uncovered.
                        alpha*=Clamp((r-.806)*96);
                        if(r<.856)paint=ink.Mix(edge,.47);
                        else if(r<.883)paint=metal.Light(.79+shine*.45);
                        else if(r<.945)paint=edge.Mix(metal,.24+shine*.42);
                        if(r>.887 && r<.943 && Cos(angle*16)>.84)
                            paint=metal.Mix(pearl,.33);
                        if(gem<.048)paint=gem<.029?metal.Mix(pearl,.5):ink;
                    }
                    else if(piece<2)
                    {
                        alpha*=Clamp((r-.798)*96);
                        if(r<.856)alpha*=.88*Clamp((r-.798)/.056);
                        else if(r<.876)paint=edge.Mix(metal,lum-.55);
                        else if(r<.901)paint=ink.Mix(edge,.24);
                        else if(r<.949)paint=edge.Mix(metal,lum+(.918-r)*15).Light(lum+.26);
                        else if(r<.962)paint=metal.Mix(pearl,.33).Light(lum);
                        if(r>.877&&r<.909&&Cos(4*angle)>.12)
                            paint=metal.Mix(pearl,.21).Light(.91+.42*shine);
                        if(r>.904 && r<.943 && Cos(angle*16)>.95)paint=metal.Light(1.45);
                        if(gem<.084)
                        {
                            alpha=1;
                            paint=gem>.068?ink:gem>.039?sun.Light(.86-v*.25):
                                foam.Light(major<.911?.73:1.55);
                        }
                        // Gold connectors on the diagonals, broad enamel
                        // surfaces and distinct cardinal markers at small sizes.
                        if (r>.889 && r<.964 && Cos(4*angle)<-.964)
                            paint=ink.Mix(sun,Clamp(.6+.35*shine));
                        if(spark<.16 && r>.85)paint=paint.Mix(pearl,1-spark*6.2);
                    }
                    else if(piece==3)
                    {
                        // Translucent outer well. Four shallow notches give
                        // orientation without a metallic rim over the terrain.
                        double edgeFade=Clamp((1-r)*24);
                        double depth=Clamp(.29+.57*r*r+.14*v);
                        paint=new Paint(0x102e39,.105).Mix(new Paint(0x051924,.235),depth);
                        double bevel=Clamp(1-Abs(r-.953)*34);
                        paint=paint.Mix(new Paint(0x6bbbc7,.26),bevel*(.24+.52*shine));
                        double arrow=Abs(major+.69*minor-.76);
                        double mark=Clamp((.022-arrow)*86)*Clamp((.109-minor)*90);
                        paint=paint.Mix(new Paint(0xbefff6,.57),mark);
                        alpha*=edgeFade;
                    }
                    else
                    {
                        // Four small highlights along a continuous rounded lip.
                        double face=Clamp(.44-.43*v-.09*u+.12*Cos(4*angle)*r);
                        paint=new Paint(0x082b43,.66).Mix(new Paint(0x117d92,.56),face);
                        paint=paint.Mix(new Paint(0x39cacc,.68),Pow(r,4)*(.37+.39*shine));
                        double crown=Pow(Clamp(1-minor*5.2),2);
                        double lip=Clamp(1-Abs(r-.862-.045*crown)*15);
                        paint=paint.Mix(new Paint(0x66e8f4,.84),lip*(.36+.59*shine));
                        double glint=Clamp(1-Abs(r-.86-.044*crown)*39)*Clamp((-v-.52)*4);
                        paint=paint.Mix(new Paint(0xa6fffd,.89),glint*.61);
                        // Narrow, concave facets. Soften the transition
                        // between them at the small Android display size.
                        double a=Abs(u)*1.10,b=Abs(v);
                        double cut=a+b+3.4*a*b;
                        double point=Clamp((.343-cut)*31);
                        double gleam=Clamp(.63-.81*v-.38*u-.21*r);
                        var star=new Paint(0x1b8fa6,.81).Mix(new Paint(0x60ece6,.88),gleam);
                        paint=paint.Mix(star,point);
                        // Preserve a soft transparent skirt for bilinear sampling.
                        alpha*=Clamp((1-r)*10);
                    }
                    paint.Write(data,((Height-1-y)*Width+x+piece*192)*4,alpha);
                }
            }

            // Chamfered score banner and purse. Geometry uses the same dimensions
            // as the GUI rects to keep diagonal cuts sharp on wide handsets.
            for(int panel=0;panel<2;panel++)
            {
                int w=panel==0?768:370,h=panel==0?132:120,oy=panel==0?192:324;
                for(int y=0;y<h;y++)
                for(int x=0;x<w;x++)
                {
                    double u=(x+.5)*2/w-1,v=(y+.5)*2/h-1;
                    double ax=Abs(u), dx=(1-ax)*w*.5,dy=(1-Abs(v))*h*.5;
                    double d=Min(Min(dx,dy),dx+dy-(panel==0?23+v*11:17));
                    var team=x<w/2?new Paint(0x1299c4):new Paint(0xc73a52);
                    var rim=panel==0?sun.Mix(team,Clamp((ax-.41)*2)):sun;
                    var paint=new Paint(0x061225,.89);
                    if(panel==0)
                    {
                        double cut=(ax-.409-v*.023)*w*.5;
                        if(cut>0)paint=paint.Mix(team,.18+.32*ax*ax+.12*Cos(v*2.9));
                        if(Abs(cut)<11)paint=paint.Mix(rim,.38*(1-Abs(cut)/11));
                        if(Abs(cut)<1.9)paint=rim.Light(.83);
                        if(Abs(cut)<9&&Abs(cut)+Abs(v)*17<8)paint=rim;
                        if(Abs(dx-25-Abs(v)*25)<4||Abs(dx-38-Abs(v)*25)<2)paint=paint.Mix(team,.82);
                    }
                    else
                    {
                        paint=paint.Mix(new Paint(0x956115),.17-.09*v+.20*ax);
                        double a=(x-61.5)/37,b=(y-59.5)/37,r=Sqrt(a*a+b*b);
                        if(r<1)
                        {
                            paint=new Paint(0xb46517).Mix(sun,.54-.5*b);
                            if(r>.84)paint=sun.Light(1-a*.28-b*.32);
                            else if(r>.74)paint=new Paint(0x834012);
                            else if(Abs(a)*1.46+Abs(b)<.65)paint=b>a?new Paint(0xae5a13):pearl;
                        }
                    }
                    if(d<9)paint=paint.Mix(ink,.55);
                    if(d<6)paint=rim.Light(.89-.21*v+.20*Cos(u*12));
                    if(d<2)paint=ink;
                    paint.Write(data,((Height-1-y-oy)*Width+x)*4,Clamp(d));
                }
            }
            ActionDetails(data);
            return data;
        }

        private static void ActionDetails(byte[] data)
        {
            var shade=new Paint(0x020c21);
            var aqua=new Paint(0x34dee9);
            var white=new Paint(0xe4ffff);
            var gold=new Paint(0xffcd58);
            void Pixel(int x,int y,Paint c,double a) =>
                c.Write(data,((Height-1-y)*Width+x)*4,a);

            // Guard badge in the unused strip to the right of the thumb.
            // Broad enamel facets and a dark cut edge survive downsampling.
            for(int y=0;y<64;y++)
            for(int x=0;x<64;x++)
            {
                double u=(x-31.5)/32,v=(y-31.5)/32,ax=Abs(u);
                double side=.84-ax-.11*(v+.9);
                double crown=v+.96-.34*ax;
                double point=.96-v-.62*ax-.66*ax*ax;
                double d=Min(side,Min(crown,point));
                if(d<=0)continue;
                var rim=aqua.Mix(white,.7-.37*v-.31*u);
                var face=new Paint(0x075788).Mix(new Paint(0x20ddca),.38-.26*v-.30*u+(u<0?.21:0));
                double gem=Clamp((.30-1.42*ax-Abs(v+.08))*32);
                var color=shade.Mix(rim,Clamp((d-.105)*32)).Mix(face.Mix(white,gem),Clamp((d-.26)*32));
                Pixel(960+x,y,color,Clamp(d*32));
            }

            // Status tiles below the guard. Distinct in silhouette and
            // value even on a busy lane or a colour-blind display.
            var colors=new[]{new Paint(0xffbe38),new Paint(0x75e2ff),new Paint(0xff6849),
                new Paint(0xb193ff),new Paint(0x3affae)};
            for(int tileIndex=0;tileIndex<colors.Length;tileIndex++)
            for(int y=0;y<32;y++)
            for(int x=0;x<32;x++)
            {
                double u=(x-15.5)/16,v=(y-15.5)/16,ax=Abs(u),ay=Abs(v);
                double edge=Min(.94-Max(ax,ay),1.52-ax-ay);
                if(edge<=0)continue;
                double mark;
                switch(tileIndex)
                {
                    case 0: // stun: flared exclamation
                        mark=Max(Min(.17-.08*v-ax,Min(.16-v,v+.68)),.19-Max(ax,Abs(v-.48)));
                        break;
                    case 1: // root: stem and branching feet
                        mark=Max(Min(.12-ax,.61-ay),Min(.17-Abs(ay-.62*ax),.61-ax));
                        break;
                    case 2: // taunt: peaked crown
                        mark=Min(.54-v,Min(.61-.23*v-ax,v+Max(.59-2*ax,1.8*ax-.59)));
                        break;
                    default: // slow / haste: opposed double chevrons
                        double t=(tileIndex==3?-v:v)-.62*ax;
                        mark=Min(.62-ax,.17-Min(Abs(t+.44),Abs(t-.08)));
                        break;
                }
                var jewel=colors[tileIndex];
                var plate=shade.Mix(jewel,.18-.13*v-.06*u);
                var color=shade.Mix(plate,Clamp((edge-.10)*16)).Mix(jewel.Mix(white,.13-.25*v),Clamp(mark*16+.5));
                Pixel(960+32*(tileIndex%2)+x,64+32*(tileIndex/2)+y,color,Clamp(edge*16));
            }

            // The dark centre gives the two-digit countdown a constant
            // background. The outer sweep fills clockwise from twelve.
            // The last two samples tuck into the gap beside the score panel.
            const int tile=62;
            for(int step=0;step<32;step++)
            {
                int ox=step<30?384+tile*(step%10):768+tile*(step-30);
                int oy=step<30?324+tile*(step/10):192;
                double head=2*PI*step/32;
                double tx=Sin(head)*.731,ty=-Cos(head)*.731;
                for(int y=0;y<tile;y++)
                for(int x=0;x<tile;x++)
                {
                    double u=(x-30.5)/31,v=(y-30.5)/31,r=Sqrt(u*u+v*v);
                    if(r>.85)continue;
                    double a=.78*Clamp((.69-r)*4.4);
                    Paint color=shade;
                    if(r>.62)
                    {
                        double theta=Atan2(u,-v);
                        if(theta<0)theta+=2*PI;
                        double band=Abs(r-.731);
                        a=Max(a,.88*Clamp((.114-band)*27));
                        double progress=Clamp((head-theta)*21);
                        if(step>0)
                        {
                            double arc=Clamp((.056-band)*27)*progress;
                            color=shade.Mix(aqua.Mix(white,.16+.39*theta/head),arc);
                            double range=Sqrt((u-tx)*(u-tx)+(v-ty)*(v-ty));
                            if(range<.09)
                            {
                                color=color.Mix(gold.Mix(white,Clamp(1-range*17)),Clamp((.09-range)*24));
                                a=Max(a,Clamp((.103-range)*24));
                            }
                        }
                    }
                    Pixel(ox+x,oy+y,color,a);
                }
            }

            // Selection brackets lie outside the icon, even when a cast
            // is buffered in the last moments of a cooldown.
            for(int y=0;y<128;y++)
            for(int x=0;x<128;x++)
            {
                double u=(x-63.5)/64,v=(y-63.5)/64,r=Sqrt(u*u+v*v);
                if(r<.70||r>1)continue;
                double cut=Cos(4*Atan2(v,u));
                double band=Abs(r-.899);
                double a=.30*Clamp(1-Abs(r-.84)*7);
                var c=aqua;
                if(cut>-.46)
                {
                    double edge=.021+.027*(cut+.46);
                    double stroke=Clamp((edge-band)*51)*Clamp((cut+.46)*9);
                    c=aqua.Mix(white,stroke);
                    a=Max(a,stroke);
                }
                Pixel(896+x,192+y,c,a);
            }

            // The stroke narrows to a leaf at the rim. A single rotated
            // tile carries the wake, lit arc and the forward point.
            for(int y=0;y<64;y++)
            for(int x=0;x<128;x++)
            {
                double u=(x+.5)/128,v=Abs(y-31.5)/32;
                double r=Sqrt(u*u+.059*v*v);
                double fade=Clamp((1-v)*3.2);
                double wake=Clamp((u-.22)*1.6)*Clamp((1-r)*7)*(1-v*v)*.46;
                double arc=Clamp(1-Abs(r-.932)*33)*fade;
                double tip=Clamp((.983-u-.208*v)*96)*Clamp((u+.105*v-.847)*96)*Clamp((.64-v)*16);
                var color=aqua.Mix(white,Max(arc*.65,tip*Clamp(.9-v)));
                Pixel(768+x,256+y,color,fade*Max(wake,Max(arc*.81,tip*.94)));
            }

            // Soft underprint for short and long localised skill names.
            for(int y=0;y<68;y++)
            for(int x=0;x<370;x++)
            {
                double u=Abs((x-184.5)/185),v=Abs((y-33.5)/34);
                double alpha=.79*Clamp((1-u)*3.85)*Clamp((1-v)*2.6);
                Pixel(x,444+y,shade,alpha);
            }
        }
    }
}
