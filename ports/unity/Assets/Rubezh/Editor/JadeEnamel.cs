using System;
using static System.Math;

namespace Rubezh.EditorTools
{
    // One RGBA atlas baked when preparing the scene. The small diamonds are cut
    // directly into the ring, without extra overlays or a custom UI shader.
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
                var metal=piece==1?sun:piece==2?new Paint(0x96a8c1):new Paint(0x85f6ff);
                var edge=piece==1?new Paint(0xad6226):new Paint(0x227fa0);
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
                    if(piece<3)
                    {
                        alpha*=Clamp((r-.798)*96);
                        if(r<.856)alpha*=.88*Clamp((r-.798)/.056);
                        else if(r<.876)paint=edge.Mix(metal,lum-.55);
                        else if(r<.901)paint=ink.Mix(edge,.24);
                        else if(r<.949)paint=edge.Mix(metal,lum+(.918-r)*15).Light(lum+.26);
                        else if(r<.962)paint=metal.Mix(pearl,.33).Light(lum);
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
                        paint=new Paint(0x0a3657,.33).Mix(new Paint(0x33c8ea,.48),Pow(r,6));
                        if(r>.94)paint=foam.Light(.83+shine*.31);
                        if(r>.963)paint=new Paint(0x08586e,.38);
                        if(r>.865&&r<.88&&Cos(angle*12)>.12)paint=new Paint(0x9bfeff,.55);
                        double chevron=major+minor*.76;
                        if(minor<.12&&chevron>.745&&chevron<.81)paint=foam;
                        if(r<.47)paint=new Paint(0x143a5b,.31);
                    }
                    else
                    {
                        paint=new Paint(0x053851,.93).Mix(new Paint(0x198caa,.92),.45-v*.57);
                        if(r>.835)paint=edge.Mix(foam,lum*.72);
                        if(r>.91)paint=foam.Light(lum);
                        if(r>.948)paint=ink;
                        if(major+minor*1.52<.60)paint=foam.Light(v>u?.84:1.52);
                        if(major+minor*1.52<.38)paint=pearl;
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
            return data;
        }
    }
}
