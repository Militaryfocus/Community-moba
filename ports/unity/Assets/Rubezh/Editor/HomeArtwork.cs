using System;
using static System.Math;

namespace Rubezh.EditorTools
{
    // Baked once in the editor. Buttons on the left, emblems and a window on
    // the right. All drawing coordinates start in the upper left.
    internal static class HomeArtwork
    {
        private static double Clamp(double x) => Max(0, Min(1, x));
        private static int Blend(int a, int b, double amount)
        {
            double t = Clamp(amount);
            int Channel(int shift)
            {
                int x = (a >> shift) & 255, y = (b >> shift) & 255;
                return (int)(x + (y-x)*t + .5) << shift;
            }
            return Channel(16) | Channel(8) | Channel(0);
        }

        // A separate sheet keeps the launcher, modal and HUD UVs intact.
        // Row order follows HeroCatalog and ArenaRole, then the mode grid.
        public static byte[] BakeSigns()
        {
            const int size=80, width=4*size;
            var bytes=new byte[width*width*4];
            for(int id=0;id<16;id++)
            for(int y=0;y<size;y++)
            for(int x=0;x<size;x++)
            {
                int n=0;
                for(int j=0;j<4;j++)
                    if(Sign(id,(x+.25+.5*(j%2))*.8-32,(y+.25+.5*(j/2))*.8-32))n++;
                if(n==0)continue;
                int at=((width-1-id/4*size-y)*width+id%4*size+x)*4;
                int color=Blend(id<6?0xffefbf:0xe7fff9,id<6?0xe6a24b:0x58cbc9,(y+x*.32)/size);
                bytes[at]=(byte)(color>>16);bytes[at+1]=(byte)(color>>8);
                bytes[at+2]=(byte)color;bytes[at+3]=(byte)((n*255+2)/4);
            }
            return bytes;
        }

        private static bool Sign(int id,double x,double y)
        {
            double a=Abs(x),b=Abs(y),r=Sqrt(a*a+b*b);
            double u=(x-y)*.7071,v=Abs(x+y)*.7071;
            if(Max(a,b)>28)return false;
            switch(id)
            {
                case 0: // Shield
                    return a<22 && y>-26+.36*a && y<27-.61*a-a*a*.027 &&
                        (a>=15 || y<-18+.36*a || y>18-.61*a-a*a*.028 || a<3.3);
                case 1: // Sword with a transverse guard
                    return v<Min(6,(35-u)*.55) && u>-8 || v<15 && Abs(u+10)<3.3 ||
                        v<3.5 && u< -10 && u> -30 || v+Abs(u+30)<6;
                case 2: // Twin blades
                    return Abs(a-11+y*.24)<Min(5,(26-y)*.55) && y> -15 ||
                        b>15 && y<0 && Abs(a-16)<4 && b<25 || Abs(y+13)<3 && Abs(a-14)<12;
                case 3: // Crystal
                    return a*.82+b*.54<12 || Abs(a*.80+b*.55-15)<2.5 && b<12 ||
                        Abs(a-22)+Abs(y+15)<5;
                case 4: // Bow and arrow
                    return Abs(u-17+v*v/23)<3 && v<25 ||
                        v<2.8 && u> -29 && u<34 || Abs(32-u-v)<3.5 && v<12;
                case 5: // Healing cross with rising wings
                    return a<5 && y> -25 && y<12 || a<17 && Abs(y+8)<5 ||
                        a<25 && Abs(y+.65*a-21)<4;
                case 6: // EXP, two upward chevrons
                    return a<23 && (Abs(y-.75*a+22)<5 || Abs(y-.75*a-1)<5);
                case 7: // Gold, coin with a diamond cutout
                    return r<24 && (r>18 || r<13 && a+b>6);
                case 8: // Mid, diagonal lane between two corner posts
                    return v<4.5 && Abs(u)<32 || x*y>0 && Max(a,b)<22 && Max(a,b)>15 && Min(a,b)>2;
                case 9: // Jungle canopy
                    return a<5 && b<24 || (b<23 && y<16 && a<(y+26)*.55 &&
                        (a>5 || y<4)) || a<23 && y>4 && y<18 && a>12 && a<y+8;
                case 10: // Roam compass
                    return (r<24 && r>18 && v>9) || Abs(u)*.32+v<9 && Abs(u)>3;
                case 11: // Story book
                    return a>2 && a<26 && Abs(y+Min(a,16)*.36)<18 &&
                        (a<7 || a>20 || Abs(y+Min(a,16)*.36)>12 || Abs(y+6)<2);
                case 12: // Spectator eye
                    return r<7 || a<27 && Abs(b-17+.023*x*x)<3.5;
                case 13: // Replay
                    return x> -6 && x<12 && b<(13-x)*.67 ||
                        r>17 && r<24 && !(x< -6 && y<0) || Abs(x+20)<9 && y<1 && y>Abs(x+20)-11;
                case 14: // Match history
                    return a<22 && b<23 && (a>16 || b>17 || a<11 && (Abs(y-7)<3 || Abs(y+7)<3));
                case 15: // Squad
                    return x*x+(y+11)*(y+11)<90 || a<12 && y>3+a*.36 && y<21 ||
                        (a-20)*(a-20)+(y+6)*(y+6)<41 || a>16 && a<27 && y>5 && y<16;
                default:return false;
            }
        }

        public static byte[] Bake()
        {
            var rgba = new byte[1024*512*4];
            void Set(int x, int y, int rgb, double alpha)
            {
                int p = 4*((511-y)*1024+x);
                rgba[p]=(byte)(rgb>>16); rgba[p+1]=(byte)(rgb>>8); rgba[p+2]=(byte)rgb;
                rgba[p+3]=(byte)(255*Clamp(alpha)+.5);
            }
            // Inlaid metal, clipped corners and a narrow rim. Transparent
            // gutters stop neighbouring cells bleeding into one another.
            for (int row=0; row<5; row++)
            {
                bool panel=row==4, gold=row==0 || row==3, pressed=row==2 || row==3;
                int height=panel?256:128;
                for (int y=0;y<height;y++)
                for (int x=0;x<512;x++)
                {
                    double u=x/511.0, v=(double)y/(height-1);
                    double a=Min(x,511-x)-2, b=Min(y,height-1-y)-2;
                    double d=Min(Min(a,b),(a+b-(panel?11:17))*.7071);
                    if (d<0) continue;
                    double glint=Clamp(1-Abs(u+.075*v-.25)*3.3);
                    int hi=gold?0xfff4bc:0xb8e6e5, lo=gold?0x975321:0x295469;
                    int rim=Blend(lo,hi,.72-v*.58+glint*.56);
                    int c;
                    if (panel) c=Blend(0x102e3e,0x07121f,v+.15*u);
                    else if (gold)
                    {
                        c=Blend(0xffe49c,0xd18a39,v);
                        c=Blend(c,0xfff4c6,.20*glint+.16*Clamp(1-Abs(v-.13)*5));
                        c=Blend(c,0x91441e,.26*Clamp(1-a/58));
                    }
                    else c=Blend(0x1f4757,0x0b1d2c,v+.11*u);
                    // Shared metalwork. The body stays quiet underneath text.
                    double edge=Clamp(1-a/72);
                    double facet=Clamp(1-Abs(a-b*.72-7)/3.2);
                    if (panel)
                    {
                        double sky=Clamp(1-Abs(.5-u)*2);
                        c=Blend(c,0x19566a,.28*sky*(1-v));
                        if (a<67 && b<38 && Abs(a+b*.85-42)<1.45) c=0xbd9252;
                        if (a<4 && b>18) c=Blend(c,0x74d9de,.37);
                    }
                    else
                    {
                        c=Blend(c,gold?0xffefb5:0x68c6cd,edge*(.12+facet*.44));
                        if (d>10 && a<42 && b<41 && Abs(a+b-39)<1.32)
                            c=gold?0xfff0b5:0xc9a568;
                        if (b>11 && b<13 && a>36)
                            c=Blend(c,gold?0xfff2c9:0x7ed2dc,.18);
                    }
                    if (pressed) c=Blend(c,gold?0x90420d:0x249baf,.38);
                    if(d<2.1)c=rim;
                    else if(d<4)c=Blend(lo,0x010b13,.58);
                    else if(d<7 && !panel)c=Blend(rim,c,.48);
                    else if(d<9 && !panel)c=Blend(c,lo,.62);
                    if(a<52 && b<27 && Abs(a+b-28)<1.9)c=gold?0xfff4b4:0x80b9c3;
                    if(panel && b<2 && Abs(u-.5)<.2)c=Blend(rim,0xfed795,1-Abs(u-.5)*5);
                    Set((panel?512:0)+x,(panel?256:row*128)+y,c,Clamp(d+.25)*(gold?1:.975));
                }
            }

            // Supersampled insignia. Coordinates use a 64 by 64 design grid.
            void Emblem(int index, Func<double,double,int> sample)
            {
                for(int y=0;y<128;y++)
                for(int x=0;x<128;x++)
                {
                    int r=0,g=0,b=0,count=0;
                    for(int i=0;i<4;i++)
                    {
                        int c=sample((x+(i%2)*.5+.25)*.5,(y+(i/2)*.5+.25)*.5);
                        if(c<0)continue;
                        count++; r+=c>>16; g+=(c>>8)&255; b+=c&255;
                    }
                    if(count>0)Set(512+index%4*128+x,index/4*128+y,
                        (r/count<<16)|(g/count<<8)|b/count,count*.25);
                }
            }
            const int pearl=0xffefb7, sun=0xeaa24b, mint=0x9fe5e5, ice=0xe6fcff, ink=0x43220c;
            // A citadel encircling the central jade shard.
            Emblem(0,(x,y)=>{
                double a=Abs(x-32);
                if(a*.55+Abs(y-35)*.27<3)return x<32?ice:0x4abcbf;
                if(a<5 && y>3+a*1.7 && y<19+a*1.4)return x<32?pearl:sun;
                if(a>=9 && a<18 && y>10+(a-9)*.84 && y<46-.65*a)return x<32?pearl:sun;
                if(a<26 && y>47-a*.91 && y<59-a*.91)return x<32?sun:pearl;
                if(a>=20 && a<30 && y>13+(30-a)*.49 && y<20+(30-a)*.95)return pearl;
                return -1;
            });
            // Hero helmet with an open visor.
            Emblem(1,(x,y)=>{
                double a=Abs(x-32);
                if(a<3 && y>4 && y<35)return ice;
                if(a<22 && y>9+a*a/30 && y<25+a*.12)return a<5?mint:ice;
                if(a<18 && y>31-a*.03 && y<57-a*.55 && (a>10 || y<35.5))return mint;
                if(a<4 && y>32 && y<48-a)return ice;
                return -1;
            });
            Emblem(2,(x,y)=>{
                double a=Abs(x-32), z=y+a*.52;
                if(a<27 && y-a*.52>5 && z<33)return ice;
                if(a<25 && ((z>39 && z<45)||(z>51 && z<57)))return mint;
                return -1;
            });
            Emblem(3,(x,y)=>{
                double a=Abs(x-32), b=Abs(y-32), r=Sqrt(a*a+b*b);
                if(r<5 || (r>20 && r<24))return ice;
                if(Min(a,b)<2.4 && r>12 && r<29)return mint;
                return -1;
            });
            Emblem(4,(x,y)=>{
                // Project on the two blades. Each has a taper, guard and pommel.
                for (int dir=-1;dir<=1;dir+=2)
                {
                    double u=(x-32)*dir, v=y-32, t=v-u, w=Abs(v+u);
                    if (t> -52 && t<20 && w<Min(5.1,(t+52)*.58))return ink;
                    if (Abs(t-21)<3 && w<15)return ink;
                    if (t>22 && t<42 && w<3.2)return ink;
                    if (Abs(t-42)+w<6.4)return ink;
                }
                return -1;
            });
            Emblem(5,(x,y)=>{
                double a=x-32, b=y-32, r=Sqrt(a*a+b*b);
                if (r>16 && r<21.5+6*Clamp(4*Cos(8*Atan2(b,a))))return mint;
                return r<10 && r>5?ice:-1;
            });
            Emblem(6,(x,y)=>{
                if(y>51 && y<55 && x>7 && x<57)return mint;
                if(y<47 && ((x>11&&x<20&&y>31)||(x>27&&x<36&&y>20)||(x>43&&x<52&&y>8)))return ice;
                return -1;
            });
            Emblem(7,(x,y)=>{
                double a=Abs(x-32), b=Abs(y-32);
                if (a+b<12)return x<32?pearl:sun;
                return Abs(a+b-23)<3.5?pearl:-1;
            });
            return rgba;
        }
    }
}
