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

        // Reuse the shore solver at bake time. The runtime has no access to
        // editor cartography and never samples the ground or creates emitters.
        private static Vector3[] JadeBankOffsets()
        {
            float[] degrees={-43,-67,-27,126,150,100};
            var points=new Vector3[degrees.Length];
            for(int i=0;i<points.Length;i++)
            {
                bool vault=i>=3;
                float a=degrees[i]*Mathf.Deg2Rad;
                float r=JadeCartography.SpringRadius(a,vault?4.90f:4.50f,vault);
                points[i]=Polar(Vector3.zero,r-(vault?.68f:1.04f),a,.045f);
            }
            return points;
        }

        // Restrict the carvings to the coves between the grove and ruin paths.
        // Every section follows the same waterline as the baked ground.
        private static void LaySpring(GameObject root,Vector2 site,float radius,bool guardian,Material paint)
        {
            var center=OnGround(site,0);
            var m=new LandscapeMesh();
            var basalt=new Color(.14f,.22f,.28f);
            var slate=new Color(.30f,.42f,.44f);
            var pearl=new Color(.86f,.94f,.82f,.83f);
            Vector3 Bank(float degrees,float inset,float height)
            {
                float a=degrees*Mathf.Deg2Rad;
                return Polar(center,JadeCartography.SpringRadius(a,radius,guardian)+inset,a,height);
            }

            // A crest narrows into the water at both ends. Bury the ends
            // below the ground mesh (-.055) so there are no cut-off faces.
            void Shoal(float from,float to,float inset,float width,float rise)
            {
                Vector3[] prev=null;
                for(int i=0;i<=7;i++)
                {
                    float t=i/7f;
                    float a=Mathf.Lerp(from,to,t);
                    float swell=4*t*(1-t);
                    float w=width*(.08f+.92f*swell);
                    float h=Mathf.Lerp(-.085f,rise,swell*(.72f+.56f*t));
                    float spine=inset+w*(.32f-t);
                    var next=new[]{
                        Bank(a,spine-w,-.09f), Bank(a,spine-w*.45f,h*.62f-.034f),
                        Bank(a,spine-w*.18f,h), Bank(a,spine+w*.15f,h-.009f),
                        Bank(a,spine+w,-.09f)};
                    if(i>0)
                    {
                        void Face(int j,Color low,Color high)=>
                            m.Quad(prev[j],next[j],next[j+1],prev[j+1],low,high);
                        Face(0,JadeInk,guardian?basalt:JadeTurquoise);
                        Face(1,guardian?slate:JadeTurquoise,guardian?basalt:pearl);
                        Face(2,guardian?JadeBronze:pearl,guardian?JadeGilt:JadePale);
                        Face(3,guardian?slate:JadePale,JadeInk);
                    }
                    prev=next;
                }
            }

            // The crowns and the split lintels are deliberately low:
            // a silhouette on the far bank cannot conceal a whole hero.
            // Unlike the pedestal, none of this relief casts a shadow.
            void Relic(float degrees,float inset,float height,int lean,bool watch)
            {
                var origin=Bank(degrees,inset,-.02f);
                var inward=(center-origin).normalized;
                var side=Vector3.Cross(Vector3.up,inward);
                var ore=watch?new Color(.44f,.24f,.56f):JadeTurquoise;
                var flame=watch?new Color(.95f,.44f,.86f):new Color(.39f,1f,.88f);
                Vector3 P(float x,float y,float z)=>origin+side*(x+.10f*lean*y)+
                    Vector3.up*(height*y)+inward*z;
                Lathe(m,origin,new[]{-.12f,.067f,.097f,.145f},new[]{.42f,.43f,.38f,.34f},
                    new[]{JadeInk,slate,JadeGilt,basalt},8);
                Vector3 Edge(int index,float level)
                {
                    float angle=index*Mathf.PI/4f;
                    return P(.262f*Mathf.Cos(angle),level,.25f*Mathf.Sin(angle));
                }
                Vector3 Lip(int index)=>Edge(index,index%8%3==0?.966f:index%8%3==1?.664f:.782f);
                for(int i=0;i<8;i++)
                {
                    var a=Lip(i);
                    var b=Lip(i+1);
                    var face=i%2==0?slate:basalt;
                    m.Quad(Edge(i,.041f),Edge(i+1,.041f),b,a,JadeInk,face);
                    m.Triangle(a,b,P(0,.68f,0),face,JadeGilt,JadeInk);
                }
                if(!watch)return;
                // Two ridged pauldrons, a lowered visor, a crystalline beak.
                for(int k=-1;k<=1;k+=2)
                {
                    var elbow=P(.38f*k,.35f,.219f);
                    var spike=P(.536f*k,1.08f,-.044f);
                    var high=P(.08f*k,.82f,.185f);
                    var fold=P(.32f*k,.728f,.346f);
                    m.Triangle(elbow,spike,fold,basalt,slate,JadeBronze);
                    m.Triangle(spike,high,fold,JadeGilt,basalt,slate);
                    m.Triangle(high,fold,elbow,slate,JadeBronze,basalt);
                    int start=m.Points.Count;
                    m.Triangle(P(0,.64f,.289f),P(.19f*k,.76f,.245f),P(.09f*k,.619f,.253f),
                        pearl,ore,flame);
                    m.Triangle(P(0,.54f,.364f),P(.109f*k,.97f,.21f),
                        P(0,1.22f,.13f),ore,flame,pearl);
                    for(int i=start;i<m.Points.Count;i++)m.UV[i]=new Vector2(96,.63f);
                }
            }

            if(guardian)
            {
                // A partly submerged basalt vault seen across the pool.
                // The inner gold reveal follows the underside of the arch,
                // leaving open water beneath the raised central keystone.
                Vector3[] prev=null;
                for(int i=0;i<=20;i++)
                {
                    float t=i/20f;
                    float a=Mathf.Lerp(107,144,t);
                    float crown=4*t*(1-t);
                    float soffit=-.51f+.98f*crown;
                    float lift=(i==9||i==11)?.09f:i==10?.18f:0;
                    float top=soffit+.32f+lift+.045f*Mathf.Sin(3.8f*i);
                    float x=-.17f-.16f*t;
                    var next=new[]{
                        Bank(a,x-.23f,soffit), Bank(a,x-.29f,soffit+.072f),
                        Bank(a,x-.29f,top-.10f), Bank(a,x-.20f,top),
                        Bank(a,x+.17f,top-.04f), Bank(a,x+.28f,top-.14f),
                        Bank(a,x+.22f,soffit)};
                    if(i>0)
                    {
                        var stone=i%5<2?basalt:JadeInk;
                        var trim=i==10||i==11?JadeGilt:slate;
                        void Face(int j,int k,Color low,Color high)=>
                            m.Quad(prev[j],next[j],next[k],prev[k],low,high);
                        Face(0,1,JadeBronze,JadeGilt);
                        Face(1,2,stone,slate);
                        Face(2,3,JadeBronze,JadeGilt);
                        Face(3,4,trim,stone);
                        Face(4,5,slate,basalt);
                        Face(5,6,stone,basalt);
                        Face(6,0,basalt,JadeInk);
                    }
                    prev=next;
                }
                Relic(103,-.24f,.94f,-1,true);
                Relic(148,-.21f,.97f,1,true);
                Relic(155,-.29f,.48f,-1,false);
                Shoal(95,108,-.19f,.45f,.13f);
                Shoal(144,162,-.06f,.56f,.29f);
                Shoal(157,176,-.67f,.33f,.10f);
                Shoal(-83,-72,-.34f,.33f,.17f);
                Shoal(-13,-7,-.37f,.30f,.12f);
                Shoal(24,29,-.47f,.32f,.08f);
            }
            else
            {
                // Folded, ivory-tipped petals above notched, floating leaves.
                // Leave the middle of the water clear for both Spirit sites.
                void Lotus(float angle,float inset,float size)
                {
                    var hub=Bank(angle,inset,-.025f);
                    float phase=angle*Mathf.Deg2Rad;
                    for(int i=0;i<5;i++)
                    {
                        float a=phase+2.4f*i;
                        float r=size*(.46f+.10f*(i%3));
                        var pad=Polar(hub,size*(.77f+.08f*i),a,.004f*i);
                        for(int k=0;k<10;k++)
                        {
                            float b=a+.29f+.57f*k;
                            m.Triangle(pad,Polar(pad,r,b+.57f,.033f),Polar(pad,r,b,.033f),
                                JadeInk,new Color(.25f,.65f,.46f),new Color(.49f,.76f,.42f));
                        }
                    }
                    for(int k=0;k<13;k++)
                    {
                        bool bud=k>=8;
                        float a=phase+(bud?(k-8)*2*Mathf.PI/5+.38f:k*Mathf.PI/4);
                        float reach=size*(bud?.51f:1f);
                        var tip=Polar(hub,reach,a,size*(bud?.84f:.44f));
                        var keel=Polar(hub,reach*.57f,a,size*(bud?.41f:.17f));
                        var left=Polar(hub,reach*.61f,a+.43f,size*.34f);
                        var right=Polar(hub,reach*.61f,a-.43f,size*.34f);
                        var blush=new Color(.97f,.61f,.65f);
                        m.Triangle(hub,left,keel,blush,JadePale,pearl);
                        m.Triangle(hub,keel,right,blush,pearl,JadePale);
                        m.Triangle(keel,left,tip,pearl,blush,pearl);
                        m.Triangle(keel,tip,right,pearl,pearl,blush);
                    }
                    Lathe(m,hub,new[]{size*.13f,size*.49f,size*.55f},
                        new[]{size*.10f,size*.21f,size*.14f},new[]{JadeBronze,JadeGilt,JadePale},6);
                }
                Relic(97,-.18f,.69f,-1,false);
                Relic(166,-.25f,.76f,1,false);
                Relic(-68,-.08f,.36f,1,false);
                Relic(-29,-.13f,.46f,-1,false);
                for(int k=0;k<5;k++)
                {
                    float a=108+8.7f*k;
                    float h=.135f-.033f*k;
                    m.Quad(Bank(a,-.08f,-.105f),Bank(a+7.82f,-.08f,-.105f),
                        Bank(a+7.82f,-.26f,h-.019f),Bank(a,-.26f,h),JadeInk,JadeBronze);
                    m.Quad(Bank(a,-.26f,h),Bank(a+7.82f,-.26f,h-.019f),
                        Bank(a+7.82f,-.74f,-.09f),Bank(a,-.74f,-.09f),JadePale,JadeTurquoise);
                }
                Shoal(-87,-58,-.04f,.46f,.11f);
                Shoal(-69,-41,-.54f,.38f,.06f);
                Shoal(-39,-17,-.03f,.59f,.16f);
                Shoal(-23,-9,-.64f,.30f,.055f);
                Shoal(94,101,-.29f,.30f,.08f);
                Shoal(164,173,-.27f,.32f,.11f);
                Lotus(-43,-1.03f,.61f);
                Lotus(-67,-.94f,.36f);
                Lotus(-27,-1.28f,.33f);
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
