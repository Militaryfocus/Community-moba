using Rubezh.Preview;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Both fountains and the neutral plinths are baked with the court
        // palette. All placement comes from the map used by the server.
        private static readonly Color JadeBronze = new Color(.62f,.37f,.15f);
        private static readonly Color JadeGilt = new Color(.96f,.77f,.40f,.83f);
        private static readonly Color JadePale = new Color(.91f,.88f,.72f);
        private static readonly Color JadeInk = new Color(.105f,.238f,.29f);
        private static readonly Color JadeTurquoise = new Color(.16f,.57f,.57f);

        private static void BuildJadeSanctuaries(GameObject root,SkirmishView.Map map,
            Vector2 spirit,Vector2 guardian,Material paint)
        {
            int index=0;
            foreach(var s in map.stones)
            {
                var at=new Vector3(s.pos[0],0,s.pos[1]);
                var mesh=new LandscapeMesh();
                CutJadeShrine(mesh,at,s.radius,s.kind=="heal");
                float extent=0;
                foreach(var v in mesh.Points)
                {
                    var d=v-at;
                    extent=Mathf.Max(extent,d.x*d.x+d.z*d.z);
                }
                if(Mathf.Abs(Mathf.Sqrt(extent)-s.radius)>.0001f)
                    throw new BuildFailedException("Jade shrine must meet its collision radius");
                PersistLandscapeCell(root,"Jade-Shrine-"+index++,mesh,paint,true);
            }
            LaySpring(root,spirit,4.50f,false,paint);
            LaySpring(root,guardian,4.90f,true,paint);
            LayKingfishers(root,paint);
        }

        private static void CutJadeShrine(LandscapeMesh m,Vector3 at,float radius,bool heal)
        {
            var glow=heal?new Color(.87f,.60f,1f,.03f):new Color(1f,.81f,.26f,.03f);
            var deep=heal?new Color(.39f,.16f,.76f,.56f):new Color(.98f,.29f,.07f,.56f);
            var ice=new Color(1,.99f,.85f,.12f);
            // Octagonal cloisonné bowl, rolled lip, raised gold rim.
            Lathe(m,at,new[]{-.08f,.04f,.12f,.15f,.33f,.44f,.49f,.52f,.53f},
                new[]{radius,radius,.89f,.73f,.65f,.79f,.78f,.70f,.56f},
                new[]{JadeInk,JadeInk,JadePale,JadeBronze,JadeInk,JadeTurquoise,JadeGilt,JadeBronze,deep},12);
            for(int i=0;i<6;i++)
            {
                float a=i*Mathf.PI/3f+.25f;
                float h=(i%2==0?1.18f:.86f)+(heal?.04f:0);
                Vector3 tip=Polar(at,.85f,a+.34f,h);
                Vector3 stem=Polar(at,.69f,a-.26f,.15f);
                Vector3 ridge=Polar(at,.90f,a,.54f);
                Vector3 inner=Polar(at,.55f,a,.59f);
                Vector3 l=Polar(at,.76f,a-.29f,.55f), r=Polar(at,.76f,a+.26f,.55f);
                m.Triangle(stem,l,ridge,JadeBronze,JadeGilt,JadePale);
                m.Triangle(stem,ridge,r,JadeBronze,JadePale,JadeGilt);
                m.Triangle(l,tip,ridge,JadeGilt,JadePale,JadeBronze);
                m.Triangle(ridge,tip,r,JadePale,JadeGilt,JadeBronze);
                m.Triangle(inner,tip,l,JadeInk,JadeGilt,JadeTurquoise);
                m.Triangle(r,tip,inner,JadeTurquoise,JadeGilt,JadeInk);
                // A suspended, cut gemstone. Alternating facets stay visible
                // from above, even when the base is hidden by a monster.
                Vector3 lo=Polar(at,.355f,a,1.21f), hi=Polar(at,.355f,a+Mathf.PI/3,1.21f);
                Vector3 shoulder=Polar(at,.26f,a+.21f,1.51f);
                Vector3 next=Polar(at,.26f,a+.21f+Mathf.PI/3,1.51f);
                Color face=i%2==0?deep:glow;
                m.Triangle(at+Vector3.up*.70f,lo,hi,glow,face,deep);
                m.Triangle(lo,shoulder,hi,face,ice,glow);
                m.Triangle(shoulder,next,hi,ice,face,glow);
                m.Triangle(shoulder,at+Vector3.up*1.91f,next,face,ice,glow);
            }
        }

        // The broken edge of a flooded stair has gaps where the soft banks
        // lead back onto the jungle tracks. No vertical wall at water level.
        private static void LaySpring(GameObject root,Vector2 site,float radius,bool guardian,Material paint)
        {
            var center=OnGround(site,0);
            var m=new LandscapeMesh();
            var slate=new Color(.32f,.47f,.47f);
            var lip=new Color(.62f,.73f,.63f);
            var pearl=new Color(.76f,.96f,.85f,.66f);
            float turn=guardian?2.45f:-.64f;
            for(int i=0;i<32;i++)
            {
                if(i%16>=10 || i==4 || i==23)continue;
                float a=turn+i*Mathf.PI/16,b=a+.184f;
                float inset=-.15f+.09f*Mathf.Sin(i*2.15f);
                float y=-.006f+.011f*Mathf.Cos(i*4);
                Vector3 A(float t,float d,float h)=>Polar(center,JadeCartography.SpringRadius(t,radius,guardian)+inset+d,t,h);
                void Strip(float x,float z,float h,float k,Color l,Color u)=>
                    m.Quad(A(a,x,h),A(b,x,h),A(b,z,k),A(a,z,k),l,u);
                Strip(-.32f,-.24f,-.062f,y,JadeInk,slate);
                Strip(-.24f,-.16f,y,y,i%4==1?JadeGilt:lip,lip);
                Strip(-.16f,.11f,y,y,slate,i%3==1?lip:JadeTurquoise);
                Strip(.11f,.17f,y,y,JadeBronze,JadeGilt);
                Strip(.17f,.32f,y,-.064f,slate,JadeInk);
            }
            for(int i=0;i<9;i++)
            {
                float a=turn+i*2.4f, r=1.38f+(i%4)*.37f;
                for(int j=0;j<6;j++)
                {
                    float b=a+j*.076f, d=b+.076f;
                    float W(int k)=>.003f+.019f*Mathf.Sin(Mathf.PI*k/6);
                    m.Quad(Polar(center,r-W(j),b,-.022f),Polar(center,r+W(j),b,-.022f),
                        Polar(center,r+W(j+1),d,-.022f),Polar(center,r-W(j+1),d,-.022f),JadeTurquoise,pearl);
                }
            }
            for(int j=0;j<4;j++)
            {
                float a=turn+(j%2)*Mathf.PI+(j<2?.75f:2.47f);
                var stalk=Polar(center,radius-.97f,a,0);
                for(int i=0;i<5;i++)
                {
                    float t=a+2.40f*i;
                    var hub=Polar(stalk,.28f+.078f*i,t,-.024f);
                    float r=.19f+.07f*(i%3);
                    for(int k=0;k<8;k++)
                    {
                        float b=t+.71f*k;
                        m.Triangle(hub,Polar(hub,r,b+.71f,.019f),Polar(hub,r,b,.019f),
                            JadeInk,new Color(.18f,.59f,.40f),new Color(.46f,.72f,.36f));
                    }
                }
                for(int k=0;k<14;k++)
                {
                    bool high=k>=7;
                    float t=k*2*Mathf.PI/7+(high?.44f:0);
                    var heart=Polar(stalk,.03f,t,-.02f);
                    var tip=Polar(stalk,high?.18f:.31f,t,high?.28f:.14f);
                    var keel=Polar(stalk,high?.11f:.17f,t,.13f);
                    var rim=guardian?JadePale:new Color(1f,.76f,.79f);
                    var flower=guardian?JadeGilt:new Color(.92f,.25f,.46f);
                    foreach(int sign in new[]{-1,1})
                    {
                        var edge=Polar(stalk,.17f,t+sign*.43f,.062f);
                        m.Triangle(heart,edge,keel,flower,rim,pearl);
                        m.Triangle(keel,edge,tip,pearl,rim,flower);
                    }
                }
                Lathe(m,stalk,new[]{0f,.165f,.22f},new[]{.063f,.092f,.05f},
                    new[]{JadeBronze,JadeGilt,pearl},7);
            }
            PersistLandscapeCell(root,guardian?"Jade-Tidal-Stair":"Jade-Lotus-Stair",m,paint,false);
        }

        // Two kingfishers dive past each other. The diagonal of the emblem
        // follows the wave route. Open stone between feathers is intentional.
        private static void LayKingfishers(GameObject root,Material paint)
        {
            var mesh=new LandscapeMesh();
            var sea=new Color(.18f,.42f,.45f);
            var gilt=new Color(.81f,.68f,.41f);
            var bone=new Color(.79f,.79f,.64f);
            for(int half=0;half<2;half++)
            {
                float sign=half==0?.70710678f:-.70710678f;
                Vector3 V(float x,float z)=>new Vector3(sign*(x-z),-.017f,sign*(x+z));
                for(int i=0;i<3;i++)
                {
                    // Ridged wing feathers with fine, individually set gold tips.
                    var a=V(1.19f-.33f*i,.42f-.12f*i);
                    var b=V(1.57f-.39f*i,1.29f-.19f*i);
                    var c=V(.42f-.43f*i,1.84f-.27f*i);
                    var d=V(-1.08f-.26f*i,1.92f-.42f*i);
                    var e=V(.30f-.33f*i,1.56f-.27f*i);
                    var f=V(.93f-.34f*i,1.22f-.23f*i);
                    mesh.Triangle(a,b,f,JadeInk,sea,JadeTurquoise);
                    mesh.Triangle(f,b,c,bone,gilt,bone);
                    mesh.Triangle(f,c,e,sea,JadeTurquoise,JadeInk);
                    mesh.Triangle(e,c,d,JadeBronze,gilt,bone);
                }
                var head=V(1.44f,.18f);
                var crest=V(2.17f,.69f);
                var eye=V(1.77f,.12f);
                var throat=V(1.63f,-.37f);
                var beak=V(1.17f,-1.20f);
                mesh.Triangle(head,crest,eye,JadeInk,sea,bone);
                mesh.Triangle(head,eye,throat,JadeTurquoise,sea,JadeInk);
                mesh.Triangle(throat,eye,beak,JadeBronze,gilt,bone);
                mesh.Triangle(V(1.32f,.36f),head,throat,bone,gilt,JadeBronze);
                mesh.Triangle(V(1.32f,.36f),V(1.51f,1.08f),crest,JadeTurquoise,sea,JadeInk);
                mesh.Triangle(V(1.32f,.36f),crest,head,bone,gilt,JadeBronze);
                for(int i=0;i<3;i++)
                {
                    float r=2.36f+.21f*i;
                    mesh.Triangle(V(r,.41f-.084f*i),V(r+.76f,0),V(r+.22f,.33f-.084f*i),
                        JadeInk,gilt,sea);
                }
                mesh.Triangle(V(0,.45f),V(.44f,0),V(0,0),gilt,JadeBronze,bone);
                mesh.Triangle(V(.44f,0),V(0,-.45f),V(0,0),JadeBronze,gilt,JadeTurquoise);
            }
            PersistLandscapeCell(root,"Jade-Kingfishers",mesh,paint,false);
        }
    }
}
