using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // All forms are modelled in the editor. Each falcon is a single mesh,
        // including its eyes, lamellar armour, gilded feather edges and heart.
        private sealed class JadeCarving
        {
            private readonly LandscapeMesh mesh = new LandscapeMesh();
            private readonly Color ink = new Color(.052f,.106f,.146f);
            private readonly Color pine = new Color(.095f,.245f,.252f);
            private readonly Color jade = new Color(.17f,.394f,.379f);
            private readonly Color cloud = new Color(.87f,.831f,.705f);
            private readonly Color stone = new Color(.54f,.605f,.585f);
            private readonly Color brass = new Color(.66f,.365f,.118f);
            private readonly Color gold = new Color(.98f,.70f,.29f);
            private readonly Color edge = new Color(1f,.885f,.598f);
            private readonly Color enamel, silk, spark, light;
            private static readonly Vector3 Front = new Vector3(0,0,-1);
            private static readonly Vector3 Up = Vector3.up;

            public JadeCarving(int team)
            {
                enamel = team==0 ? new Color(.045f,.29f,.54f) : new Color(.54f,.09f,.115f);
                silk = team==0 ? new Color(.035f,.68f,.87f) : new Color(.93f,.26f,.19f);
                spark = team==0 ? new Color(.06f,.80f,1f,.13f) : new Color(1f,.215f,.13f,.13f);
                light = team==0 ? new Color(.67f,1f,1f,.02f) : new Color(1f,.875f,.495f,.02f);
            }

            private static Color Mix(Color a,Color b,float t) => Color.Lerp(a,b,t);
            private static Vector3 V(float x,float y,float z) => new Vector3(x,y,z);
            private static Vector3 Bend(Vector3 a,Vector3 b,Vector3 c,float t) =>
                Vector3.Lerp(Vector3.Lerp(a,b,t),Vector3.Lerp(b,c,t),t);

            private void Join(Vector3[] a,Vector3[] b,Color[] ca,Color[] cb)
            {
                for (int i=0; i<a.Length; i++)
                {
                    int j=(i+1)%a.Length;
                    mesh.Triangle(a[i],b[i],b[j],ca[i],cb[i],cb[j]);
                    mesh.Triangle(a[i],b[j],a[j],ca[i],cb[j],ca[j]);
                }
            }

            private void Cap(Vector3[] p,Color color,bool top)
            {
                for (int i=1; i<p.Length-1; i++)
                    if (top) mesh.Triangle(p[0],p[i+1],p[i],color,color,color);
                    else mesh.Triangle(p[0],p[i],p[i+1],color,color,color);
            }

            private readonly struct Cut
            {
                public readonly float y,x,z,offset;
                public readonly Color color;
                public Cut(float height,float width,float depth,Color tint,float forward=0)
                { y=height; x=width; z=depth; color=tint; offset=forward; }
            }

            // Chamfered rectangles, optionally softened at their corners.
            // Identical angular samples keep continuous bevels on curved cuts.
            private void Block(Vector3 at,int sides,float roundness,params Cut[] cuts)
            {
                var prev=new Vector3[sides];var old=new Color[sides];
                for (int k=0;k<cuts.Length;k++)
                {
                    var cut=cuts[k];
                    var next=new Vector3[sides];var tone=new Color[sides];
                    for (int i=0;i<sides;i++)
                    {
                        float a=(i+.5f)*2f*Mathf.PI/sides;
                        float x=Mathf.Cos(a),z=Mathf.Sin(a);
                        float r=Mathf.Lerp(1f/Mathf.Max(Mathf.Abs(x),Mathf.Abs(z)),1,roundness);
                        next[i]=at+V(x*r*cut.x,cut.y,z*r*cut.z+cut.offset);
                        tone[i]=Mix(cut.color,ink,.045f+.042f*z);
                    }
                    if (k==0) Cap(next,cut.color,false);
                    else Join(prev,next,old,tone);
                    if (k==cuts.Length-1) Cap(next,cut.color,true);
                    prev=next;old=tone;
                }
            }

            // A folded blade tapers along a quadratic spine. The central ridge
            // and the reverse are separate facets, so it also reads from above.
            private void Quill(Vector3 a,Vector3 b,Vector3 c,float width,float depth,
                Color root,Color tip,Color trim,Vector3 normal,int steps=4)
            {
                Vector3[] prev=null;
                Color[] old=null;
                for (int k=0;k<=steps;k++)
                {
                    float t=k/(float)steps;
                    Vector3 p=Bend(a,b,c,t);
                    Vector3 tangent=Vector3.Lerp(b-a,c-b,t).normalized;
                    Vector3 side=Vector3.Cross(tangent,normal).normalized;
                    Vector3 face=Vector3.Cross(side,tangent);
                    float size=k==steps?.035f:(.66f+.53f*Mathf.Sin(t*4.3f))*(1f-.32f*t);
                    Vector3 w=side*(width*size),d=face*(depth*size);
                    var next=new[] {p+w,p+w*.73f+d*.49f,p+d,p-w*.73f+d*.49f,p-w,p-d*.62f};
                    Color baseTone=Mix(root,tip,t),lip=Mix(root,trim,Mathf.Clamp01(.32f+t));
                    var tone=new[] {lip,baseTone,Mix(baseTone,tip,.49f),baseTone,lip,Mix(baseTone,ink,.22f)};
                    if (k==0) Cap(next,root,false);
                    else Join(prev,next,old,tone);
                    if (k==steps) Cap(next,tip,true);
                    prev=next;old=tone;
                }
            }

            private void Prism(Vector3 p,float w,float h,int sides,Color low,Color high)
            {
                var prev=new Vector3[sides];var old=new Color[sides];
                for (int k=0;k<2;k++)
                {
                    var next=new Vector3[sides];var tone=new Color[sides];
                    for (int j=0;j<sides;j++)
                    {
                        float a=2f*Mathf.PI*(j+k*.32f)/sides;
                        float r=w*(k==0?1f:.79f);
                        next[j]=p+V(r*Mathf.Cos(a),h*(k==0?-.09f:.41f),r*Mathf.Sin(a));
                        tone[j]=Mix(low,high,(k==0?.08f:.43f)+(j%3)*.145f);
                    }
                    if (k>0) Join(prev,next,old,tone);
                    var end=p+Up*(k==0?-h:h);
                    for (int j=0;j<sides;j++)
                    {
                        int n=(j+1)%sides;
                        Color tint=Mix(low,high,(j%2==0?.10f:.34f)+k*.43f);
                        if (k==0) mesh.Triangle(end,next[j],next[n],low,tint,tone[n]);
                        else mesh.Triangle(end,next[n],next[j],high,tone[n],tint);
                    }
                    prev=next;old=tone;
                }
            }

            private void Foot(bool core)
            {
                // 24-sided ground contact matches the simulation circle to
                // within 0.86% even along the middle of a chord.
                Block(Vector3.zero,24,1f,
                    new Cut(-.063f,1,1,ink),new Cut(.052f,1,1,pine),
                    new Cut(.113f,.944f,.944f,stone),new Cut(.127f,.912f,.912f,cloud));
                Block(Vector3.zero,8,.42f,
                    new Cut(.099f,.80f,.80f,pine),new Cut(.176f,.795f,.795f,ink),
                    new Cut(.23f,.74f,.74f,brass),new Cut(.247f,.73f,.73f,gold),
                    new Cut(.252f,.66f,.66f,jade),new Cut(.38f,.56f,.56f,pine));
                for (int i=0;i<4;i++)
                {
                    float a=Mathf.PI*(.25f+.5f*i);
                    Vector3 ray=V(Mathf.Cos(a),0,Mathf.Sin(a));
                    Quill(ray*.842f+Up*.081f,ray*.685f+Up*.52f,ray*.48f+Up*.87f,
                        .183f,.137f,stone,cloud,brass,ray,3);
                    Quill(ray*.925f+Up*.127f,ray*.861f+Up*.446f,ray*.585f+Up*.739f,
                        .061f,.039f,brass,gold,edge,ray,4);
                    Prism(ray*.841f+Up*.357f,.053f,.13f,5,enamel,core?spark:silk);
                    Vector3 front=V(Mathf.Cos(a-Mathf.PI*.25f),0,Mathf.Sin(a-Mathf.PI*.25f));
                    Prism(front*.736f+Up*.258f,.102f,.182f,4,pine,gold);
                    Prism(front*.79f+Up*.255f,.064f,.098f,4,enamel,silk);
                }
            }

            private void Falcon()
            {
                Block(Vector3.zero,8,.32f,
                    new Cut(.29f,.48f,.50f,ink),new Cut(.52f,.465f,.41f,jade),
                    new Cut(.99f,.29f,.285f,pine,.094f),new Cut(1.32f,.32f,.31f,ink,.08f),
                    new Cut(1.43f,.45f,.375f,brass),new Cut(1.535f,.42f,.36f,gold),
                    new Cut(1.62f,.30f,.32f,jade),new Cut(1.86f,.257f,.265f,ink,-.06f));
                for (int s=-1;s<=1;s+=2)
                {
                    Vector3 P(float x,float y,float z) => V(x*s,y,z);
                    // Swept primaries form an open V framing the heart.
                    for (int i=0;i<4;i++)
                    {
                        Vector3 a=P(.19f,1.39f-i*.129f,.105f-i*.043f);
                        Vector3 b=P(.62f+i*.044f,1.69f-i*.20f,.17f-i*.092f);
                        Vector3 c=P(.69f+i*.091f,2.82f-i*.333f,.31f-i*.155f);
                        Quill(a,b,c,.155f-i*.014f,.126f,i%2==0?enamel:pine,
                            i%2==0?silk:jade,gold,Front);
                        Quill(Bend(a,b,c,.42f)+Front*.102f,b*.28f+c*.72f+Front*.064f,
                            c+Front*.024f,.055f,.043f,brass,edge,gold,Front,3);
                    }
                    // White mantle, long folded breast plate and brow.
                    Quill(P(.21f,1.24f,-.14f),P(.49f,1.71f,-.29f),P(.62f,2.28f,-.128f),
                        .158f,.135f,stone,cloud,gold,Front);
                    Quill(P(.12f,.44f,-.39f),P(.41f,1.06f,-.27f),P(.71f,1.78f,-.31f),
                        .172f,.135f,pine,cloud,brass,Front);
                    Quill(P(.10f,.55f,-.42f),P(.25f,.96f,-.40f),P(.51f,1.5f,-.422f),
                        .054f,.062f,brass,gold,edge,Front);
                    Quill(P(.055f,1.15f,-.25f),P(.295f,1.465f,-.429f),P(.365f,1.98f,-.315f),
                        .121f,.084f,enamel,silk,gold,Front);
                    Quill(P(.058f,1.709f,-.547f),P(.234f,1.765f,-.582f),P(.324f,2.034f,-.312f),
                        .104f,.080f,ink,pine,ink,Front);
                    Quill(P(.079f,1.794f,-.551f),P(.31f,1.94f,-.46f),P(.394f,2.185f,-.172f),
                        .084f,.08f,brass,edge,gold,Front);
                    Quill(P(.105f,1.743f,-.604f),P(.167f,1.733f,-.611f),P(.272f,1.841f,-.535f),
                        .036f,.038f,spark,light,spark,Front,3);
                }
                // The head is pulled forward of the crystal for the fixed
                // elevated battle camera. The hooked bill casts its own shadow.
                Block(Vector3.zero,8,.44f,
                    new Cut(1.488f,.18f,.178f,pine,-.213f),
                    new Cut(1.705f,.219f,.199f,ink,-.335f),
                    new Cut(1.825f,.22f,.207f,cloud,-.346f),
                    new Cut(1.94f,.178f,.235f,cloud,-.238f),
                    new Cut(2.004f,.095f,.173f,edge,-.143f));
                Quill(V(0,1.823f,-.48f),V(0,1.843f,-.778f),V(0,1.57f,-.775f),
                    .102f,.085f,gold,brass,edge,Up,5);
                Quill(V(0,1.842f,-.42f),V(0,2.12f,-.222f),V(0,2.022f,.19f),
                    .099f,.070f,brass,gold,edge,Up);
                Prism(V(0,.854f,-.328f),.13f,.337f,6,enamel,spark);
                Prism(V(0,2.508f,.095f),.283f,.607f,7,enamel,spark);
                Prism(V(.014f,2.57f,-.165f),.081f,.278f,5,spark,light);
                for (int s=-1;s<=1;s+=2)
                    Prism(V(s*.369f,2.415f,.13f),.061f,.181f,5,silk,light);
            }

            private void Palace()
            {
                Block(Vector3.zero,8,.5f,
                    new Cut(.32f,.56f,.55f,ink),new Cut(.505f,.537f,.51f,enamel),
                    new Cut(.606f,.492f,.49f,gold),new Cut(.631f,.47f,.47f,edge),
                    new Cut(.769f,.385f,.385f,pine),new Cut(.855f,.46f,.45f,jade),
                    new Cut(.933f,.44f,.43f,cloud),new Cut(.956f,.432f,.433f,enamel));
                for (int i=0;i<16;i++)
                {
                    float a=i*Mathf.PI/8f;
                    Vector3 Pool(float angle) => V(.385f*Mathf.Cos(angle),.964f,.385f*Mathf.Sin(angle));
                    mesh.Triangle(Up*.963f,Pool(a+Mathf.PI/8f),Pool(a),spark,enamel,i%2==0?silk:enamel);
                }
                // A layered lotus cradles the lower point of the floating heart.
                for (int i=0;i<8;i++)
                {
                    float a=Mathf.PI*(.125f+.25f*i);
                    Vector3 ray=V(Mathf.Cos(a),0,Mathf.Sin(a));
                    Vector3 side=V(-ray.z,0,ray.x);
                    float h=i%2==0?1.27f:1.45f;
                    Quill(ray*.36f+Up*.47f,ray*.713f+Up*.842f,ray*.524f+Up*h,
                        .202f,.106f,enamel,silk,gold,ray,5);
                    Quill(ray*.558f+Up*.589f,ray*.723f+Up*.850f,ray*.54f+Up*(h-.039f),
                        .064f,.051f,brass,edge,gold,ray,4);
                    Quill(ray*.515f+Up*.379f,ray*.733f+Up*.544f,ray*.738f+side*.181f+Up*.871f,
                        .123f,.097f,stone,cloud,gold,ray);
                }
                // Twin crane prows. Their long necks curve away from the jewel.
                for (int s=-1;s<=1;s+=2)
                {
                    Vector3 P(float x,float y,float z) => V(x*s,y,z);
                    for (int i=0;i<5;i++)
                    {
                        var a=P(.23f,.70f+i*.073f,.11f);
                        var b=P(.72f+i*.044f,1.76f-i*.128f,.19f-i*.119f);
                        var c=P(.49f+i*.104f,3.05f-i*.393f,.64f-i*.23f);
                        Quill(a,b,c,.192f-i*.012f,.111f,i%2==0?pine:enamel,
                            i%2==0?cloud:silk,gold,Front,6);
                        var rail=Bend(a,b,c,.4f)+Front*.103f;
                        Quill(rail,Bend(a,b,c,.72f)+Front*.094f,c+Front*.014f,
                            .041f,.031f,brass,gold,edge,Front);
                    }
                    var neck=P(.475f,1.185f,-.337f);
                    var head=P(.54f,1.907f,-.445f);
                    Quill(neck,P(.307f,1.696f,-.482f),head,.137f,.118f,jade,cloud,gold,Front,6);
                    Quill(neck+Front*.086f,P(.317f,1.685f,-.672f),head+Front*.066f,
                        .049f,.04f,brass,edge,gold,Front,6);
                    Block(head,8,.36f,new Cut(-.094f,.11f,.097f,ink),new Cut(.042f,.145f,.114f,cloud),
                        new Cut(.134f,.098f,.082f,edge));
                    Quill(head,P(.717f,1.981f,-.501f),P(.791f,1.714f,-.559f),
                        .089f,.076f,gold,brass,edge,Up,5);
                    Quill(head+Up*.08f,P(.46f,2.154f,-.344f),P(.414f,2.221f,-.125f),
                        .082f,.059f,brass,edge,gold,Front,4);
                    Prism(head+P(.042f,.052f,-.118f),.031f,.067f,5,spark,light);
                    Quill(P(.105f,.58f,-.551f),P(.29f,.85f,-.827f),P(.42f,1.316f,-.62f),
                        .108f,.087f,enamel,cloud,gold,Front,4);
                }
                Prism(V(0,2.353f,.078f),.427f,1.183f,8,enamel,spark);
                Prism(V(0,2.399f,-.309f),.128f,.623f,6,silk,light);
                for (int s=-1;s<=1;s+=2)
                {
                    Prism(V(.438f*s,2.63f,-.033f),.063f,.239f,5,silk,light);
                    Prism(V(.276f*s,3.146f,.057f),.046f,.155f,5,enamel,spark);
                    Quill(V(0,1.25f,-.029f),V(.49f*s,2.31f,-.28f),V(.18f*s,3.21f,-.057f),
                        .025f,.023f,brass,edge,gold,Front,8);
                }
                Prism(V(0,1.044f,-.736f),.135f,.399f,6,enamel,spark);
            }

            public Mesh Monument(string name,bool core)
            {
                Foot(core);
                if (core) Palace(); else Falcon();
                float reach=0;
                foreach (var v in mesh.Points)
                    reach=Mathf.Max(reach,Mathf.Sqrt(v.x*v.x+v.z*v.z));
                if (Mathf.Abs(reach-1f)>.001f || mesh.Triangles.Count/3>(core?8000:3500))
                    throw new BuildFailedException($"Invalid jade silhouette {name} {reach}m {mesh.Triangles.Count/3} tris");
                var baked=mesh.Build(name);
                string path=Generated+"/"+name+".asset";
                var saved=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (saved==null) { AssetDatabase.CreateAsset(baked,path); saved=baked; }
                else { EditorUtility.CopySerialized(baked,saved); Object.DestroyImmediate(baked); }
                Debug.Log($"JADE_MONUMENT_OK {name} {mesh.Triangles.Count/3} tris, radial={reach:F4}");
                return saved;
            }


            // Broad pavers with cut corners. Their tops and the metal strokes
            // above them stay below the .02 m walk plane, including at spawn.
            private void Paver(Vector3 center, Vector3 x, Vector3 z, Color color)
            {
                var offsets=new[] { x-z*.85f,x+z*.85f,x*.85f+z,z-x*.85f,
                    -1f*x+z*.85f,-1f*x-z*.85f,-.85f*x-z,.85f*x-z };
                Vector3[] prev=new Vector3[8],next=new Vector3[8];
                for (int i=0;i<8;i++)
                {
                    prev[i]=center+offsets[i]-Up*.014f;
                    next[i]=center+offsets[i]*.929f;
                }
                for (int i=0;i<8;i++)
                {
                    int j=(i+1)%8;
                    mesh.Quad(prev[i],next[i],next[j],prev[j],Mix(color,ink,.36f),Mix(color,cloud,.28f));
                    mesh.Triangle(center,next[j],next[i],color,color,Mix(color,stone,.15f));
                }
            }

            private void Stroke(Vector3 a,Vector3 b,Vector3 c,float width,Color lo,Color hi)
            {
                Vector3 previous=a,outer=a;
                for (int i=0;i<=6;i++)
                {
                    float t=i/6f;
                    var at=Bend(a,b,c,t);
                    var side=Vector3.Cross(Up,Vector3.Lerp(b-a,c-b,t)).normalized;
                    var half=side*(width*(.12f+.88f*Mathf.Sin(Mathf.PI*t)));
                    if (i>0)
                    {
                        mesh.Triangle(previous,at-half,at+half,lo,lo,hi);
                        mesh.Triangle(previous,at+half,outer,lo,hi,hi);
                    }
                    previous=at-half;
                    outer=at+half;
                }
            }

            // A crane tail is inlaid at each of the three exits. Their axes
            // come from the same first segments the units follow in play.
            private void Threshold(Vector3 center, Vector3 along)
            {
                var across=Vector3.Cross(Up,along);
                for (int i=0;i<3;i++)
                for (int j=-1;j<=1;j++)
                {
                    float half=.644f-.055f*i;
                    var at=center+along*(4.02f+i*.838f)+across*(j*half*2f);
                    Paver(at-Up*.023f,across*(half-.009f),along*.407f,
                        j==0?Mix(stone,cloud,.26f):Mix(stone,jade,.24f));
                }
                for (int s=-1;s<=1;s+=2)
                {
                    // Keep the plumage inside its approach sector. The side
                    // lanes meet mid at just under 58 degrees on this court.
                    Vector3 F(float x,float z,float height) =>
                        center+along*z+across*(s*x*.51f)+Up*height;
                    Stroke(F(.067f,3.78f,-.004f),F(1.38f,3.27f,-.004f),F(1.92f,2.014f,-.004f),
                        .148f,pine,jade);
                    Stroke(F(.113f,3.79f,.002f),F(1.41f,3.21f,.002f),F(1.96f,2.028f,.002f),
                        .039f,brass,gold);
                    Stroke(F(.20f,4.17f,-.004f),F(1.55f,3.87f,-.004f),F(1.81f,2.97f,-.004f),
                        .099f,enamel,jade);
                    Stroke(F(.21f,3.583f,-.004f),F(.33f,2.65f,-.004f),F(.85f,1.94f,-.004f),
                        .117f,enamel,silk);
                    Stroke(F(.44f,3.178f,.002f),F(.86f,2.84f,.002f),F(1.15f,1.957f,.002f),
                        .063f,brass,gold);
                    Stroke(F(.12f,4.38f,-.007f),F(1.13f,4.04f,-.007f),F(1.21f,5.79f,-.007f),
                        .09f,pine,jade);
                    Stroke(F(.29f,4.47f,.001f),F(.97f,4.41f,.001f),F(1.18f,5.243f,.001f),
                        .047f,brass,gold);
                }
                Stroke(center+along*3.25f+Up*.009f,center+along*3.96f+Up*.009f,
                    center+along*5.29f+Up*.009f,.145f,enamel,silk);
            }

            private void Court(SkirmishView.Map map,Vector3 center)
            {
                Block(center,8,.08f,
                    new Cut(-.061f,4.20f,4.20f,pine),new Cut(-.048f,4.15f,4.15f,cloud),
                    new Cut(-.045f,4.027f,4.027f,gold),new Cut(-.039f,3.945f,3.945f,pine));
                var ahead=V(.70710678f,0,.70710678f);
                var side=Vector3.Cross(Up,ahead);
                for (int i=-3;i<=3;i++)
                for (int j=-3;j<=3;j++)
                {
                    if (Mathf.Abs(i)+Mathf.Abs(j)>4) continue;
                    var pt=center+(side*i+ahead*j)*1.164f;
                    var tint=Mix(stone,cloud,.38f+.11f*Mathf.Sin(i*3.136f+j*4.69f));
                    if (Mathf.Abs(i)==3 || Mathf.Abs(j)==3) tint=Mix(tint,jade,.43f);
                    if (i*i+j*j<=2) tint=Mix(tint,pine,.53f);
                    Paver(pt-Up*.012f,side*.569f,ahead*.569f,tint);
                }
                for (int s=-1;s<=1;s+=2)
                {
                    Vector3 F(float x,float z,float y) => center+ahead*z+side*(s*x)+Up*y;
                    for (int k=0;k<4;k++)
                    {
                        float x=k*.33f;
                        Stroke(F(1.54f+x,-1.304f,-.004f),F(2.55f+x,-1.61f,-.004f),
                            F(1.73f+x*1.73f,-3.7f+x*1.81f,-.004f),.125f,pine,jade);
                        Stroke(F(1.67f+x,-1.33f,.002f),F(2.45f+x,-1.61f,.002f),
                            F(1.8f+x*1.73f,-3.6f+x*1.81f,.002f),.046f,brass,gold);
                    }
                }
                for (int i=0;i<6;i++)
                for (int j=-2;j<=2;j++)
                    Paver(center+side*(j*1.021f)-ahead*(4.47f+i*.75f)-Up*.028f,
                        side*.50f,ahead*.371f,j==0?stone:Mix(stone,jade,.39f));
                foreach (var route in map.routes)
                {
                    var delta=route.points[1].Value-route.points[0].Value;
                    Threshold(center,V(delta.X,0,delta.Y).normalized);
                }
            }


            // Ridged clay tiles over a concave roof. The eaves turn upwards
            // at the corners. Both faces terminate in a gilded fascia.
            private void Roof(float baseY,float span,float depth,float rise,int sections)
            {
                for (int side=-1;side<=1;side+=2)
                {
                    Vector3 Point(int i,int j)
                    {
                        float x=i*2f/sections-1f;
                        float t=j*.25f;
                        float up=x*x*x*x*(.14f+.35f*t)*rise;
                        float tile=i%2==0?.018f:0f;
                        return V(x*span*(.71f+.29f*t),baseY+rise*(1-t)*(1-t)+up+tile,t*depth*side);
                    }
                    for (int i=0;i<sections;i++)
                    {
                        for (int j=0;j<4;j++)
                        {
                            var a=Point(i,j);var b=Point(i,j+1);
                            var c=Point(i+1,j+1);var d=Point(i+1,j);
                            var lo=i%2==0?ink:pine;
                            var hi=i%2==0?jade:Mix(jade,stone,.19f);
                            if (side>0) mesh.Quad(a,b,c,d,lo,hi);
                            else mesh.Quad(d,c,b,a,hi,lo);
                        }
                        var p=Point(i,4);var q=Point(i+1,4);
                        var a0=p-Up*.085f;var a1=q-Up*.085f;
                        var a2=a0-Up*.149f;var a3=a1-Up*.149f;
                        if (side<0)
                        {
                            mesh.Quad(p,q,a1,a0,edge,brass);
                            mesh.Quad(a0,a1,a3,a2,jade,ink);
                        }
                        else
                        {
                            mesh.Quad(q,p,a0,a1,edge,brass);
                            mesh.Quad(a1,a0,a2,a3,jade,ink);
                        }
                    }
                    for (int k=-1;k<=1;k+=2)
                    {
                        int end=k<0?0:sections;
                        var tip=Point(end,4);
                        var foot=Point(end,0);
                        for (int j=0;j<4;j++)
                        {
                            var a=Point(end,j);var b=Point(end,j+1);
                            var bottom=V(a.x,baseY-.19f,a.z);
                            var lower=V(b.x,baseY-.19f,b.z);
                            if (side*k>0) mesh.Quad(a,b,lower,bottom,gold,pine);
                            else mesh.Quad(b,a,bottom,lower,gold,pine);
                        }
                        Quill(foot,Point(end,2)-Up*(rise*.225f),tip+V(k*.20f,.26f,side*.21f),
                            .105f,.091f,brass,gold,edge,Up,6);
                        Prism(tip-Up*.433f,.123f,.237f,6,enamel,spark);
                    }
                }
                Block(Vector3.zero,8,0f,new Cut(baseY+rise-.139f,span*.73f,.113f,brass),
                    new Cut(baseY+rise+.08f,span*.73f,.098f,gold));
            }

            private void Gateway(SkirmishView.Map map,Vector3 center)
            {
                float back=(map.half_width+map.half_length+center.x+center.z)*.70710678f+2.58f;
                for (int i=0;i<6;i++)
                {
                    float top=.097f+.105f*i;
                    Block(V(0,0,2.29f-.41f*i),8,.008f,
                        new Cut(-.115f,2.696f,.204f,ink),new Cut(top-.042f,2.694f,.204f,jade),
                        new Cut(top,2.636f,.166f,i==5?cloud:stone));
                }
                Block(Vector3.zero,8,0f,new Cut(-.127f,4.017f,1.25f,ink,-1f),
                    new Cut(.586f,4.017f,1.25f,pine,-1f),new Cut(.657f,3.967f,1.21f,stone,-1f));
                Block(Vector3.zero,8,0f,new Cut(.64f,3.68f,.295f,ink,-.798f),
                    new Cut(2.8f,3.68f,.295f,pine,-.798f));
                for (int i=-6;i<=6;i++)
                    Block(V(i*.509f,0,-.468f),8,0f,new Cut(.648f,.047f,.053f,brass),
                        new Cut(2.738f,.047f,.053f,jade));
                for (int s=-1;s<=1;s+=2)
                {
                    Vector3 P(float x,float y,float z) => V(x*s,y,z);
                    for (int i=0;i<2;i++)
                    {
                        var pivot=P(1.67f+1.58f*i,0,.155f);
                        Block(pivot,8,.12f,
                            new Cut(.135f,.398f,.458f,ink),new Cut(.927f,.396f,.448f,cloud),
                            new Cut(1.022f,.332f,.368f,gold),new Cut(1.078f,.27f,.286f,brass),
                            new Cut(2.37f,.253f,.24f,enamel),new Cut(2.442f,.311f,.319f,gold),
                            new Cut(2.667f,.447f,.441f,jade),new Cut(2.814f,.459f,.468f,ink));
                        Prism(pivot+V(0,1.807f,.331f),.116f,.43f,5,brass,gold);
                        Prism(pivot+V(0,1.824f,.432f),.084f,.237f,5,silk,light);
                    }
                    Quill(P(1.687f,1.603f,.47f),P(1.42f,2.524f,.311f),P(.24f,2.635f,.289f),
                        .154f,.118f,brass,edge,gold,V(0,0,1));
                    Block(P(3.005f,0,1.582f),8,.04f,new Cut(-.115f,.377f,1.053f,pine),
                        new Cut(.49f,.353f,1.037f,stone),new Cut(.565f,.31f,1.025f,cloud));
                    Quill(P(3f,.614f,2.305f),P(3f,.776f,1.44f),P(3f,1.331f,.474f),
                        .168f,.142f,gold,jade,edge,Up);
                }
                Block(Vector3.zero,8,.012f,new Cut(2.554f,3.971f,1.137f,ink),
                    new Cut(2.74f,3.96f,1.13f,brass),new Cut(2.866f,3.89f,1.159f,cloud));
                Roof(2.872f,4.897f,1.437f,1.026f,24);
                Block(Vector3.zero,8,.03f,new Cut(3.27f,2.04f,.746f,pine),
                    new Cut(4.19f,2.041f,.742f,enamel),new Cut(4.247f,2.22f,.79f,gold));
                Roof(4.332f,2.923f,1.037f,.802f,16);
                Prism(V(0,5.28f,0),.225f,.641f,7,brass,gold);
                for (int s=-1;s<=1;s+=2)
                    Quill(V(0,5.13f,0),V(.754f*s,5.379f,0),V(.961f*s,5.731f,0),
                        .114f,.109f,brass,gold,edge,V(0,0,1));

                var ahead=V(.70710678f,0,.70710678f);
                var side=Vector3.Cross(Up,ahead);
                for (int i=0;i<mesh.Points.Count;i++)
                {
                    var p=mesh.Points[i];
                    mesh.Points[i]=center+side*p.x+Up*p.y+ahead*(p.z-back);
                }
            }

            private void Wall(float bound,bool west)
            {
                Vector3 At(float d) => west ? V(-bound-1.031f,0,-d) : V(-d,0,-bound-1.031f);
                Cut Rail(float h,float w,float d,Color tint) => west?new Cut(h,d,w,tint):new Cut(h,w,d,tint);
                for (int i=0;i<2;i++)
                {
                    float a=16.1f+4.84f*i;
                    Block(At(a+2.42f),8,.014f,
                        Rail(-.24f,2.442f,.726f,ink),Rail(.705f,2.422f,.677f,jade),
                        Rail(.852f,2.414f,.547f,stone),Rail(1.26f,2.396f,.482f,cloud),
                        Rail(1.34f,2.478f,.711f,brass),Rail(1.489f,2.479f,.71f,jade),
                        Rail(1.68f,2.444f,.162f,pine));
                    for (int j=0;j<3;j++)
                        Block(At(a+1.25f+1.16f*j),8,.03f,
                            Rail(.055f,.093f,.729f,ink),Rail(1.299f,.084f,.61f,pine));
                }
                for (int i=0;i<3;i++)
                {
                    var at=At(16.1f+4.84f*i);
                    float h=i==0?2.09f:i==1?2.442f:2.66f;
                    Block(at,8,.19f,
                        new Cut(-.175f,.931f,.931f,ink),new Cut(.793f,.816f,.816f,stone),
                        new Cut(.839f,.758f,.758f,cloud),new Cut(.926f,.686f,.686f,brass),
                        new Cut(h-.66f,.598f,.598f,pine),new Cut(h-.55f,.707f,.707f,cloud),
                        new Cut(h-.41f,.747f,.747f,gold),new Cut(h-.312f,.897f,.897f,ink),
                        new Cut(h,.425f,.425f,jade),new Cut(h+.104f,.34f,.34f,gold));
                    Prism(at+Up*(h+.253f),.176f,.352f,5,enamel,spark);
                    var face=west?V(1,0,0):V(0,0,1);
                    Prism(at+Up*(h*.534f)+face*.677f,.157f,h*.243f,6,enamel,silk);
                }
            }

            public int Surround(GameObject root,SkirmishView.Map map,int team,bool gate,Material paint)
            {
                var center=V(-map.core_x,0,-map.core_z);
                if (gate)
                {
                    Gateway(map,center);
                    Wall(map.half_width,true);
                    Wall(map.half_length,false);
                }
                else Court(map,center);
                for (int i=0;i<mesh.Points.Count;i++)
                {
                    var p=mesh.Points[i];
                    if (gate && Mathf.Abs(p.x)<=map.half_width && Mathf.Abs(p.z)<=map.half_length)
                        throw new BuildFailedException("Gate intrudes into playable terrain");
                    if (!gate && p.y>=.02f)
                        throw new BuildFailedException("Court above walk plane");
                    if (team==1) mesh.Points[i]=V(-p.x,p.y,-p.z);
                }
                PersistLandscapeCell(root,(gate?"Jade-Gate-":"Jade-Court-")+team,mesh,paint,gate);
                return mesh.Triangles.Count/3;
            }
        }

        private static void BuildJadeFortresses(GameObject root, SkirmishView.Map map,
            SkirmishView view, Material paint)
        {
            var falcon=new Mesh[2];
            var heart=new Mesh[2];
            for (int team=0;team<2;team++)
            {
                falcon[team]=new JadeCarving(team).Monument("Jade-Falcon-"+team,false);
                heart[team]=new JadeCarving(team).Monument("Jade-Crane-"+team,true);
                int total=new JadeCarving(team).Surround(root,map,team,false,paint)
                    +new JadeCarving(team).Surround(root,map,team,true,paint);
                if (total>10000) throw new BuildFailedException("Jade base over budget: "+total);
                Debug.Log($"JADE_COURT_OK team={team} {total} triangles");
            }
            GameObject Place(string name,Mesh mesh,float x,float z,float radius)
            {
                var obj=new GameObject(name);
                obj.transform.SetParent(root.transform,false);
                obj.transform.localPosition=new Vector3(x,0,z);
                obj.transform.localScale=new Vector3(radius,1f,radius);
                obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=obj.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=paint;
                renderer.receiveShadows=true;
                renderer.shadowCastingMode=ShadowCastingMode.On;
                return obj;
            }
            view.structureMarkers=new GameObject[map.towers.Length+2];
            for (int i=0;i<map.towers.Length;i++)
            {
                var t=map.towers[i];
                view.structureMarkers[i]=Place("Tower-"+i,falcon[t.team],t.pos[0],t.pos[1],t.radius);
            }
            for (int team=0;team<2;team++)
            {
                var p=map.Core(team);
                view.structureMarkers[map.towers.Length+team]=Place(team==0?"BlueCore":"RedCore",
                    heart[team],p.X,p.Y,map.core_radius);
            }
        }
    }
}
