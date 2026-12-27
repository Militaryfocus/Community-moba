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
            var sun=new Paint(0xffdf89);
            var foam=new Paint(0x85fffc);
            for(int piece=0;piece<5;piece++)
            {
                var metal=piece==1?sun:piece==2?new Paint(0x8995ac):new Paint(0x85f6ff);
                var edge=piece==1?new Paint(0xac5417):piece==2?new Paint(0x263344):new Paint(0x096494);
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
                        if(spark<.16 && r>.85)paint=paint.Mix(pearl,1-spark*6.2);
                    }
                    else if(piece==3)
                    {
                        // The dark outer keyline remains visible on limestone.
                        // A broken inner track stays legible in the jungle.
                        paint=new Paint(0x071c37,.34).Mix(new Paint(0x136584,.58),Pow(r,4));
                        if(r>.858)paint=new Paint(0x07172e,.53);
                        if(r>.907)paint=new Paint(0x04779b,.83);
                        if(r>.937)paint=foam.Light(.87+shine*.28);
                        if(r>.967)paint=new Paint(0x061527,.79);
                        if(r>.867&&r<.894&&Cos(angle*24)>.09)paint=new Paint(0xb7ecff,.77);
                        double chevron=major+minor*.76;
                        if(minor<.138&&chevron>.686&&chevron<.847)paint=new Paint(0x05132a,.61);
                        if(minor<.12&&chevron>.733&&chevron<.818)paint=foam;
                        if(r>.535&&r<.549&&Cos(angle*8)<.65)paint=new Paint(0x8be4fb,.48);
                        if(r<.47)paint=new Paint(0x143a5b,.31);
                    }
                    else
                    {
                        paint=new Paint(0x06223d,.98).Mix(new Paint(0x158baa,.94),
                            Clamp(.39-v*.37+.26*shine+.13*Cos(4*angle)));
                        if(r>.658&&r<.711)paint=edge.Mix(foam,.14+.32*shine);
                        if(r>.76)paint=ink;
                        if(r>.811)paint=edge.Mix(foam,.43+lum*.36);
                        if(r>.89)paint=foam.Mix(pearl,shine).Light(.73+lum*.32);
                        if(r>.943)paint=ink;
                        double star=major+minor*1.58;
                        if(star<.72)paint=new Paint(0x092b47);
                        if(star<.62)paint=foam.Light(.67+.34*Cos(4*angle+.9)+.5*shine);
                        if(star<.402)paint=pearl;
                        if(minor+major<.157)paint=new Paint(0x28cfea);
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

            // A single, right-facing compass needle. The entire wedge
            // rotates around the touch origin, with no per-frame mesh.
            for(int y=0;y<64;y++)
            for(int x=0;x<128;x++)
            {
                double u=(x+.5)/128,v=Abs(y-31.5)/32;
                double r=Sqrt(u*u+.065*v*v);
                var c=aqua;
                double a=Clamp((1-v)*4)*Clamp((u-.03)*3)*.52;
                if(r>.704&&r<.764)
                {
                    c=white;
                    a=Max(a,Clamp((1-v)*5));
                }
                double point=u+.184*v;
                if(point>.771&&point<.994&&v<.87)
                {
                    c=shade;
                    a=Clamp((.87-v)*28)*Clamp((.994-point)*111);
                    if(point>.803&&point<.959&&v<.755)
                        c=point<.854?gold:white;
                }
                if(point>=.994)a=0;
                Pixel(768+x,256+y,c,a);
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
