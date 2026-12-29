using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // A shared mesh per faction and building type. The orrery, feathers
        // and ironwork are animated in the same pass as the masonry.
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
            private readonly Color limestone = new Color(.73f,.712f,.61f);
            private readonly Color mortar = new Color(.303f,.355f,.328f);
            private readonly Color gilt = new Color(.832f,.61f,.301f);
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
                    // Leave a shadow cut below the leading edge. From the
                    // battle camera the metallic spine and the inlaid side
                    // remain separate even when the quill is a few pixels wide.
                    var raised=Mix(baseTone,tip,.53f);
                    var shade=Mix(baseTone,ink,.32f);
                    var tone=new[] {lip,baseTone,raised,shade,Mix(lip,root,.24f),shade};
                    // The tang of each quill sits inside its socket.
                    if (k>0) Join(prev,next,old,tone);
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
                        // Give the high facets a twist against a wider
                        // lower bevel. A dark face separates each pair of
                        // highlights so the lens keeps its faction colour.
                        float r=w*(k==0?1f:.71f);
                        next[j]=p+V(r*Mathf.Cos(a),h*(k==0?-.09f:.41f),r*Mathf.Sin(a));
                        float facet=j%2==0?.27f:.04f;
                        tone[j]=Mix(low,high,(k==0?.03f:.42f)+facet);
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

            // The original xz UV is unused by the vertex-painted monuments.
            // Reuse it for motion groups and fracture delays, keeping every
            // triangle in a component rigid as the structure comes apart.
            private enum Part { Stone, Flute, Wing, Crystal, Dial, Halo, Seal, Fault, TierTwo, TierThree, Petal, Conduit }
            private int tagged;
            private void Finish(Part part,float seed)
            {
                var uv=new Vector2((int)part,seed);
                for(;tagged<mesh.Points.Count;tagged++)mesh.UV[tagged]=uv;
            }

            // Segments with a bright chamfer, dark underside and gem at the
            // end. Opposite slopes produce two distinct interlocking orbits.
            private void Dial(float y,float z,float radius,float incline,int sections,int steps,bool outer)
            {
                for(int s=0;s<sections;s++)
                {
                    float turn=2*Mathf.PI/sections;
                    float start=s*turn+(outer?.24f:.04f);
                    Vector3[] prev=null;
                    Color[] old=null;
                    for(int i=0;i<=steps;i++)
                    {
                        float t=(float)i/steps;
                        float angle=start+turn*(.064f+.76f*t);
                        var ray=V(Mathf.Cos(angle),0,Mathf.Sin(angle));
                        var hub=ray*radius+V(0,y+incline*ray.x,z);
                        float weight=(outer?.057f:.048f)*(1f-t*.65f);
                        var width=ray*weight;
                        var bevel=Up*(weight*1.13f);
                        var path=new[] {hub+width,hub+bevel,hub-width,hub-bevel};
                        var tone=new[] {outer?gold:brass,edge,outer?enamel:jade,ink};
                        if(i==0)
                        {
                            Cap(path,brass,false);
                            Prism(hub,weight*1.57f,weight*2.7f,4,enamel,light);
                        }
                        else Join(prev,path,old,tone);
                        if(i==steps)Cap(path,gold,true);
                        prev=path;old=tone;
                    }
                    Finish(outer?Part.Halo:Part.Dial,(s+.5f)/sections);
                }
            }

            // Thin branches follow different faces of a flute. The break
            // appears progressively from the impact point down to the foot.
            private void Fault(Vector3 root,Vector3 tip,Vector3 across,float delay)
            {
                var left=root-across*.24f;
                var right=root+across*.24f;
                for(int i=1;i<=5;i++)
                {
                    float t=i*.2f;
                    var mid=Vector3.Lerp(root,tip,t)+across*(i%2==0?-.75f:.74f);
                    var width=across*(.32f-.26f*t);
                    mesh.Quad(left,right,mid+width,mid-width,ink,i==2?gold:brass);
                    left=mid-width;right=mid+width;
                }
                Finish(Part.Fault,delay);
            }

            private void Cradle()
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
                    Prism(ray*.841f+Up*.357f,.053f,.13f,5,enamel,spark);
                    Vector3 front=V(Mathf.Cos(a-Mathf.PI*.25f),0,Mathf.Sin(a-Mathf.PI*.25f));
                    Prism(front*.736f+Up*.258f,.102f,.182f,4,pine,gold);
                    Prism(front*.79f+Up*.255f,.064f,.098f,4,enamel,silk);
                }
            }

            // Convex and concave profiles share radial samples. The light edge
            // of each flute is backed by a dark recess, readable from above.
            private void Shaft()
            {
                const int sides=24;
                // Six recessed sills carry the feet. Warm gold only breaks
                // the profile where two stone planes meet.
                for (int k=0;k<sides;k++)
                {
                    Vector3 On(int i,float r,float y)
                    {
                        float a=(i-.5f)*2*Mathf.PI/sides;
                        return V(Mathf.Cos(a)*r,y,Mathf.Sin(a)*r);
                    }
                    float Inner(int i) => i%4<2?.851f:.725f;
                    var loA=On(k,1,-.068f);var loB=On(k+1,1,-.068f);
                    var rimA=On(k,.931f,.032f);var rimB=On(k+1,.931f,.032f);
                    var padA=On(k,Inner(k),.073f);var padB=On(k+1,Inner(k+1),.073f);
                    var footA=On(k,Inner(k)*.94f,.15f);var footB=On(k+1,Inner(k+1)*.94f,.15f);
                    var baseA=On(k,.553f,.206f);var baseB=On(k+1,.553f,.206f);
                    mesh.Quad(loB,loA,rimA,rimB,mortar,Mix(mortar,ink,.25f));
                    mesh.Quad(rimB,rimA,padA,padB,stone,Mix(stone,mortar,.36f));
                    mesh.Quad(padB,padA,footA,footB,k%4==0?gilt:mortar,k%4==0?gold:mortar);
                    mesh.Quad(footB,footA,baseA,baseB,k%4==0?limestone:stone,k%4==0?cloud:limestone);
                    mesh.Triangle(baseA,Up*.2f,baseB,mortar,mortar,mortar);
                }
                Block(Vector3.zero,12,.87f,
                    new Cut(.189f,.613f,.613f,ink),new Cut(.24f,.617f,.617f,brass),
                    new Cut(.283f,.605f,.605f,edge),new Cut(.296f,.575f,.575f,gilt));
                var courses=new[] {
                    new Cut(.28f,.509f,.041f,mortar), new Cut(.411f,.461f,.068f,stone),
                    new Cut(.627f,.337f,.068f,limestone), new Cut(.971f,.234f,.073f,limestone),
                    new Cut(1.37f,.219f,.058f,limestone),new Cut(1.78f,.208f,.041f,cloud),
                    new Cut(2.06f,.234f,.054f,stone),new Cut(2.27f,.292f,.067f,mortar)
                };
                var prev=new Vector3[sides];
                var old=new Color[sides];
                for(int k=0;k<courses.Length;k++)
                {
                    var path=new Vector3[sides];
                    var colour=new Color[sides];
                    var ring=courses[k];
                    for(int i=0;i<sides;i++)
                    {
                        float a=(i-.5f)*2*Mathf.PI/sides;
                        float r=ring.x+(i%4<2?ring.z:0);
                        path[i]=V(Mathf.Cos(a)*r,ring.y,Mathf.Sin(a)*r);
                        var recess=k>=2 && k<=5?enamel:mortar;
                        colour[i]=i%4<2?Mix(ring.color,cloud,i%4==0?.07f:.38f)
                            :Mix(ring.color,recess,i%4==2?.82f:.56f);
                    }
                    if(k>0)
                    {
                        Join(prev,path,old,colour);
                        Finish(Part.Stone,.93f-k*.068f);
                    }
                    prev=path;old=colour;
                }
                Finish(Part.Stone,.67f);
                for(int i=0;i<6;i++)
                {
                    float a=i*Mathf.PI/3;
                    var ray=V(Mathf.Cos(a),0,Mathf.Sin(a));
                    Vector3 On(float r,float h)=>ray*r+Up*h;
                    Quill(On(.825f,.132f),On(.528f,.324f),On(.351f,.933f),
                        .126f,.068f,mortar,limestone,gilt,ray,3);
                    // Gilded flying buttresses leave the exposed masonry
                    // bright, with a deep, enamelled recess behind the seam.
                    Quill(On(.464f,.525f),On(.268f,1.001f),On(.282f,2.218f),
                        .103f,.072f,stone,enamel,gilt,ray,4);
                    Quill(On(.413f,.812f),On(.349f,1.284f),On(.305f,2.062f),
                        .038f,.032f,brass,gold,edge,ray,3);
                    Prism(On(.352f,1.66f),.083f,.348f,4,enamel,spark);
                    Finish(Part.Flute,(i+.5f)/6f);
                    // A convex enamel stud bridges the flying buttress under
                    // each flute. Four facets, no extra submesh or renderer.
                    var stud=On(.553f,.565f);
                    var rim=Vector3.Cross(ray,Up)*.093f;
                    var peak=stud+ray*.113f;
                    var baseTip=On(.703f,.344f);
                    var topTip=On(.452f,.768f);
                    mesh.Triangle(baseTip,stud-rim,peak,brass,enamel,spark);
                    mesh.Triangle(stud-rim,topTip,peak,enamel,gilt,light);
                    mesh.Triangle(topTip,stud+rim,peak,gilt,silk,light);
                    mesh.Triangle(stud+rim,baseTip,peak,silk,brass,spark);
                    Finish(Part.Conduit,(i+.5f)/6f);
                    Fault(On(.387f,1.604f),On(.449f,.719f),
                        Vector3.Cross(ray,Up)*.066f,.24f+(i*5%6)*.116f);
                }
                Block(Vector3.zero,12,.89f,
                    new Cut(2.054f,.275f,.27f,brass),new Cut(2.099f,.324f,.306f,gilt),
                    new Cut(2.133f,.322f,.307f,edge),new Cut(2.267f,.353f,.339f,pine),
                    new Cut(2.46f,.444f,.401f,enamel),new Cut(2.516f,.426f,.38f,gold),
                    new Cut(2.54f,.378f,.361f,edge),new Cut(2.57f,.333f,.31f,ink));
            }

            // The crest is a torsion bow. Two forked wings draw in towards
            // the bolt. The vanes extend forward, leaving the back of the
            // tower open to the game camera for passing heroes.
            private void Falcon()
            {
                Shaft();
                Finish(Part.Stone,.35f);
                var sky=V(0,.82f,-.574f);
                for (int s=-1;s<=1;s+=2)
                {
                    Vector3 P(float x,float y,float z) => V(x*s,y,z);
                    Quill(P(.118f,2.095f,-.172f),P(.55f,2.227f,-.41f),P(.581f,2.833f,-.122f),
                        .132f,.121f,mortar,gilt,cloud,Front,4);
                    Quill(P(.161f,2.146f,-.185f),P(.483f,2.373f,-.443f),P(.514f,2.642f,-.276f),
                        .072f,.053f,enamel,silk,gold,Front,3);
                    Quill(P(.125f,2.3f,.164f),P(.491f,2.358f,.254f),P(.554f,2.801f,.243f),
                        .145f,.084f,pine,cloud,gilt,Front,3);

                    // A brass spine backs a long enamel blade. Two shorter
                    // feathers curve away at the ends revealing the gilt tip.
                    Quill(P(.092f,2.545f,.14f),P(.738f,2.248f,.011f),P(.946f,3.349f,-.169f),
                        .242f,.147f,brass,gold,edge,sky,6);
                    Quill(P(.129f,2.612f,.057f),P(.732f,2.501f,-.042f),P(.904f,3.261f,-.252f),
                        .206f,.119f,enamel,silk,gilt,sky,6);
                    Quill(P(.274f,2.764f,.018f),P(.616f,2.657f,-.153f),P(.823f,3.149f,-.276f),
                        .074f,.044f,silk,light,spark,sky,4);
                    Quill(P(.305f,2.641f,-.105f),P(.8f,2.476f,-.197f),P(.815f,2.793f,-.541f),
                        .123f,.082f,pine,silk,gold,sky,3);
                    Quill(P(.392f,2.569f,-.199f),P(.526f,2.443f,-.358f),P(.696f,2.474f,-.659f),
                        .087f,.076f,brass,edge,gold,sky,3);
                    Quill(P(.168f,2.434f,.074f),P(.667f,3.014f,.14f),P(.463f,3.181f,-.273f),
                        .088f,.061f,brass,gold,cloud,Front,4);
                    Quill(P(.135f,2.503f,-.308f),P(.392f,2.943f,-.181f),P(.213f,3.184f,-.263f),
                        .079f,.069f,brass,edge,gold,Front,4);
                    // Cheek stripes point into the socket. Keep the hot
                    // tips below the central lens so its lock remains clear.
                    Quill(P(.094f,2.165f,-.238f),P(.365f,2.443f,-.631f),P(.593f,2.738f,-.514f),
                        .086f,.061f,enamel,gilt,spark,sky,4);
                    Prism(P(.306f,2.531f,-.472f),.056f,.092f,5,silk,light);
                    Prism(P(.641f,2.881f,-.15f),.054f,.133f,5,silk,light);
                    Finish(Part.Wing,s<0?.26f:.45f);
                    // The inner guards acquire a second and third vane.
                    Quill(P(.383f,2.571f,-.23f),P(.653f,3.064f,-.34f),P(.585f,3.538f,-.104f),
                        .112f,.07f,enamel,edge,gold,sky,3);
                    Finish(Part.TierTwo,s<0?.31f:.51f);
                    Quill(P(.361f,2.675f,-.25f),P(.52f,3.229f,-.247f),P(.217f,3.602f,-.102f),
                        .091f,.074f,enamel,silk,gold,sky,3);
                    Finish(Part.TierThree,s<0?.44f:.36f);
                }
                Quill(V(0,2.263f,-.264f),V(0,2.59f,-.726f),V(0,2.806f,-.806f),
                    .186f,.099f,pine,gilt,edge,Up,4);
                Prism(V(0,2.58f,-.608f),.103f,.259f,5,enamel,spark);
                Finish(Part.Wing,.31f);
                // Lean the upper point towards the playfield, catching the
                // edge of the light under the two front facets.
                int start=mesh.Points.Count;
                Prism(V(0,3.097f,-.129f),.281f,.611f,7,enamel,spark);
                Prism(V(0,3.074f,-.367f),.097f,.386f,5,silk,light);
                for(int i=start;i<mesh.Points.Count;i++)
                {
                    var p=mesh.Points[i];
                    mesh.Points[i]=p+Front*((p.y-2.536f)*.048f);
                }
                Finish(Part.Crystal,.06f);
                Dial(2.952f,-.202f,.369f,.158f,3,5,false);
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
                Finish(Part.Stone,.63f);
                // Twin crane prows. Their long necks curve away from the jewel.
                for (int s=-1;s<=1;s+=2)
                {
                    Vector3 P(float x,float y,float z) => V(x*s,y,z);
                    for (int i=0;i<5;i++)
                    {
                        var a=P(.23f,.70f+i*.073f,.11f);
                        // Use the entire fan from a high, inward hooked
                        // primary to a short horizontal outer feather.
                        var b=P(.816f+i*.009f,1.671f-i*.125f,.136f-i*.117f);
                        var c=P(.559f+i*.092f,3.238f-i*.429f,.248f-i*.127f);
                        Quill(a,b,c,.192f-i*.012f,.111f,i%2==0?pine:enamel,
                            i%2==0?limestone:silk,gold,Front,6);
                        var rail=Bend(a,b,c,.4f)+Front*.103f;
                        Quill(rail,Bend(a,b,c,.72f)+Front*.094f,c+Front*.014f,
                            .041f,.031f,brass,gold,edge,Front);
                        Finish(Part.Wing,(i+.5f)*.134f+(s<0?.12f:0));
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
                    Prism(head+P(.042f,.052f,-.118f),.046f,.086f,5,spark,light);
                    Quill(P(.105f,.58f,-.551f),P(.29f,.85f,-.827f),P(.42f,1.316f,-.62f),
                        .108f,.087f,enamel,cloud,gold,Front,4);
                }
                Finish(Part.Flute,.51f);
                // Suspended heart and inset reflection, framed by an
                // astronomical escapement and an outer ring of jade seals.
                Prism(V(0,2.355f,-.062f),.426f,1.308f,8,enamel,spark);
                Prism(V(0,2.357f,-.444f),.128f,.76f,6,silk,light);
                Finish(Part.Crystal,.035f);
                // Eight curved strands of glass run from the lotus to the
                // heart. Stagger their roots so the near strands do not hide
                // the dark spaces between the porcelain petals.
                for (int j=0;j<8;j++)
                {
                    float a=Mathf.PI*(.125f+.25f*j);
                    var ray=V(Mathf.Cos(a),0,Mathf.Sin(a));
                    var across=Vector3.Cross(ray,Up);
                    var root=ray*.538f+Up*(j%2==0?1.19f:1.35f);
                    var elbow=ray*.41f+across*.23f+Up*1.72f;
                    var socket=ray*.186f+Up*2.08f+Front*.062f;
                    Quill(root,elbow,socket,.051f,.042f,enamel,light,spark,ray,6);
                    Finish(Part.Conduit,(j+.5f)/8f);
                }
                Dial(2.35f,-.08f,.482f,.38f,4,7,false);
                Dial(2.31f,-.08f,.534f,-.558f,4,7,true);
                for(int k=0;k<8;k++)
                {
                    float a=(k+.5f)*Mathf.PI*.25f;
                    var ray=V(Mathf.Cos(a),0,Mathf.Sin(a));
                    var side=Vector3.Cross(Up,ray);
                    var pivot=ray*.77f;
                    Quill(pivot+Up*.252f,pivot+Up*.81f+side*.208f,
                        ray*.633f+Up*1.149f+side*.343f,.121f,.085f,pine,enamel,gold,ray,4);
                    Prism(pivot+ray*.024f+Up*.75f+side*.168f,.072f,.21f,5,enamel,light);
                    Finish(Part.Seal,(k+.5f)/8f);
                    // Eight mechanical calyx leaves fold around a protected
                    // heart and open when the defence drops. Even the open
                    // state sits within the foundation radius.
                    Quill(ray*.45f+Up*.75f,ray*.596f+Up*1.25f,ray*.483f+Up*1.85f,
                        .146f,.059f,enamel,silk,edge,ray,5);
                    Quill(ray*.50f+Up*.86f,ray*.667f+Up*1.267f,ray*.503f+Up*1.791f,
                        .036f,.026f,brass,gold,light,ray,4);
                    Finish(Part.Petal,(k+.5f)/8f);
                    Fault(pivot+Up*.871f+side*.067f,pivot+ray*.087f+Up*.336f,
                        side*.095f,.27f+(k*5%8)*.081f);
                }
                for (int s=-1;s<=1;s+=2)
                {
                    Prism(V(.438f*s,2.69f,-.216f),.075f,.213f,5,silk,light);
                    Prism(V(.276f*s,3.229f,-.169f),.044f,.147f,5,enamel,spark);
                    // Polished open brackets frame the suspended heart.
                    Quill(V(.183f*s,.847f,.044f),V(.692f*s,2.561f,-.081f),V(.327f*s,3.13f,-.126f),
                        .049f,.059f,brass,edge,gold,Front,7);
                    Quill(V(.18f*s,1.194f,-.162f),V(.561f*s,2.422f,-.384f),V(.281f*s,2.719f,-.414f),
                        .064f,.044f,pine,gilt,gold,Front,7);
                    Quill(V(.274f*s,1.206f,-.088f),V(.67f*s,1.281f,-.119f),V(.879f*s,2.052f,-.428f),
                        .125f,.11f,brass,limestone,cloud,Front,6);
                }
                Prism(V(0,1.044f,-.736f),.135f,.399f,6,enamel,spark);
            }

            public Mesh Monument(string name,bool core)
            {
                if (core) { Cradle(); Palace(); }
                else
                {
                    Falcon();
                    // Tilt only the high rear feathers away from the lane.
                    // Leave the pedestal, radius and front beak unchanged.
                    for(int i=0;i<mesh.Points.Count;i++)
                    {
                        // This last group is already centred over its pivot.
                        if(mesh.UV[i].x==(int)Part.Dial)continue;
                        var v=mesh.Points[i];
                        float high=Mathf.Clamp01((v.y-2f)/.52f);
                        float rear=Mathf.Clamp01((v.z+.4f)*3f);
                        mesh.Points[i]=v+Front*(.09f*high*rear);
                    }
                }
                Finish(Part.Flute,.43f);
                float reach=0;
                foreach (var v in mesh.Points)
                    reach=Mathf.Max(reach,Mathf.Sqrt(v.x*v.x+v.z*v.z));
                if (Mathf.Abs(reach-1f)>.001f || mesh.Triangles.Count/3>(core?8000:3500))
                    throw new BuildFailedException($"Invalid jade silhouette {name} {reach}m {mesh.Triangles.Count/3} tris");
                var baked=mesh.Build(name);
                // The crystal clears its seat by a few centimetres when
                // charged. Include that travel in render culling only.
                var bounds=baked.bounds;
                bounds.Expand(new Vector3(0,.22f,0));
                baked.bounds=bounds;
                string path=Generated+"/"+name+".asset";
                var saved=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (saved==null) { AssetDatabase.CreateAsset(baked,path); saved=baked; }
                else { EditorUtility.CopySerialized(baked,saved); Object.DestroyImmediate(baked); }
                Debug.Log($"JADE_MONUMENT_OK {name} {mesh.Triangles.Count/3} tris, radial={reach:F4}");
                return saved;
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

            // Eight interlocking leaves in the courtyard. The three front
            // ones are centred on the first wave segments. The rear leaf
            // lengthens into a paved approach to the palace steps.
            private void Court(SkirmishView.Map map,Vector3 center,int team)
            {
                float turn=Mathf.PI*2;
                float[] axes=new float[8];
                for(int i=0;i<3;i++)
                {
                    var delta=map.routes[i].points[1].Value-map.routes[i].points[0].Value;
                    axes[i]=Mathf.Atan2(delta.X,delta.Y);
                }
                for(int i=3;i<8;i++)axes[i]=axes[1]+(i-1)*Mathf.PI*.25f;
                Vector3 Direction(float a)=>V(Mathf.Sin(a),0,Mathf.Cos(a));
                var pearl=Mix(limestone,stone,.42f);
                var slate=Mix(mortar,stone,.37f);
                var patina=Mix(mortar,jade,.64f);
                var enamelStone=Mix(enamel,limestone,.55f);
                // Reuse exactly the same boundary rays on adjoining panels
                // to avoid depth fights along the wraparound at the NW seam.
                var borders=new Vector3[8];
                for(int i=0;i<8;i++) borders[i]=Direction((axes[i]+(i==7?axes[0]+turn:axes[i+1]))*.5f);
                for(int sector=0;sector<8;sector++)
                {
                    float mid=axes[sector];
                    float left=sector==0?axes[7]-turn:axes[sector-1];
                    float right=sector==7?axes[0]+turn:axes[sector+1];
                    if(left>=mid || right<=mid)
                        throw new BuildFailedException("Court exits must be ordered from west to east.");
                    bool exit=sector<3,back=sector==5;
                    var along=Direction(mid);
                    var side=Vector3.Cross(Up,along);
                    Vector3[] prev=null;
                    for(int i=-6;i<=6;i++)
                    {
                        float t=Mathf.Abs(i/6f);
                        float a=Mathf.Lerp(mid,i<0?left:right,t*.5f);
                        var ray=i==-6?borders[(sector+7)%8]:i==6?borders[sector]:Direction(a);
                        float petal=1-t*t;
                        float length=exit?2.08f*(.65f*petal+.35f*(1-t)):.38f*(1-t);
                        if (back)
                        {
                            float rear=(map.half_width+map.half_length+center.x+center.z)*.70710678f+.133f;
                            length=Mathf.Lerp(rear/Mathf.Cos(a-mid)-3.98f,0f,Mathf.Clamp01(3*t-2));
                        }
                        float edgeRadius=3.98f+length;
                        Vector3 At(float r,float h=-.031f) => center+ray*r+Up*h;
                        var now=new[]
                        {
                            At(1.38f), At(1.966f), At(2.07f), At(2.16f),
                            At(2.51f+.135f*petal), At(2.598f+.135f*petal),
                            At(2.98f+.325f*petal), At(3.045f+.325f*petal),
                            At(edgeRadius-.365f), At(edgeRadius-.182f), At(edgeRadius-.113f),
                            At(edgeRadius,-.049f)
                        };
                        if(prev!=null)
                        {
                            int step=i>0?i-1:-i;
                            Color hue=Mix(pearl,stone,step*.026f);
                            void Band(int k,Color low,Color high)
                            {
                                mesh.Quad(now[k],prev[k],prev[k+1],now[k+1],low,high);
                            }
                            Band(0,mortar,patina);
                            Band(1,brass,gold);
                            Band(2,slate,mortar);
                            Band(3,pearl,limestone);
                            Band(4,step==0&&exit?gilt:mortar,slate);
                            Band(5,step==5?slate:hue,step==5?mortar:pearl);
                            Band(6,step==5?gilt:patina,step==5?gold:slate);
                            Band(7,step==5?slate:hue,step==5?patina:pearl);
                            Band(8,step==0&&exit?enamelStone:patina,slate);
                            Band(9,brass,step==5?cloud:gilt);
                            Band(10,slate,mortar);
                        }
                        prev=now;
                    }
                    Vector3 P(float x,float z,float h=-.009f) => center+along*z+side*x+Up*h;
                    if (exit)
                    {
                        // The three exit thresholds sit on the actual healing
                        // boundary. Narrow staggered rays continue into the lane.
                        // The opposite court rotates 180 degrees after
                        // baking. Restore route order so the tint and tally
                        // match the same physical lane from either spawn.
                        int route=team==0?sector:2-sector;
                        var trim=route==0?new Color(.72f,.855f,.93f):route==1?edge:gold;
                        var inlay=route==0?new Color(.26f,.33f,.48f):route==1?jade:brass;
                        float fountain=map.fountain_radius;
                        for(int mark=0;mark<=route;mark++)
                        {
                            float x=(mark-route*.5f)*.29f;
                            float d=Mathf.Sqrt(Mathf.Max(0,fountain*fountain-x*x));
                            var inlayHeel=P(x,d-.17f,.004f);var inlayTip=P(x,d+.23f,.004f);
                            mesh.Triangle(inlayHeel,P(x-.114f,d,.004f),inlayTip,inlay,trim,cloud);
                            mesh.Triangle(inlayHeel,inlayTip,P(x+.114f,d,.004f),inlay,cloud,trim);
                        }
                        // Paired ochre and enamel inlays point down the lane.
                        // Leave the central floor quiet around the five spawns.
                        for (int sign=-1;sign<=1;sign+=2)
                        {
                            Vector3 S(float x,float z,float h=-.009f)=>P(x*sign,z,h);
                            Stroke(S(.12f,2.165f),S(1.027f,2.935f),S(1.043f,4.31f),
                                .173f,inlay,enamelStone);
                            Stroke(S(.215f,2.339f,.009f),S(.984f,3.027f,.009f),S(1.043f,4.31f,.009f),
                                .061f,inlay,trim);
                            Stroke(S(.206f,2.755f),S(.68f,3.749f),S(.422f,4.671f),
                                .112f,enamelStone,inlay);
                            Stroke(S(.827f,4.108f),S(.756f,4.78f),S(.034f,5.344f),
                                .121f,inlay,trim);
                        }
                        var tip=P(0,5.108f);var heel=P(0,3.22f);
                        var l=P(-.214f,4.25f);var r=P(.214f,4.25f);
                        mesh.Triangle(heel,l,tip,slate,inlay,trim);
                        mesh.Triangle(heel,tip,r,inlay,trim,trim);
                    }
                    else if (back)
                    {
                        for(int sign=-1;sign<=1;sign+=2)
                        {
                            float x=sign*1.72f;
                            Stroke(P(x*.27f,3.19f),P(x*.92f,4.57f),P(x,8.24f),.20f,mortar,patina);
                            Stroke(P(x*.27f,3.19f,.01f),P(x*.92f,4.57f,.01f),
                                P(x,8.24f,.01f),.053f,gilt,gold);
                        }
                        Stroke(P(0,3.855f),P(0,6.113f),P(0,8.241f),.205f,patina,enamelStone);
                    }
                    else
                    {
                        for(int s=-1;s<=1;s+=2)
                            Stroke(P(s*.065f,2.207f),P(s*.779f,3.325f),P(s*.072f,4.256f),
                                .173f,slate,patina);
                        Stroke(P(0,2.661f),P(0,3.511f),P(0,4.074f),.082f,brass,gilt);
                    }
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

            // The paired gates carry the same segmented sun and suspended
            // jewel as their core. All relief sits behind the last step.
            private void SunGate()
            {
                var hub=V(0,1.695f,-.163f);
                Prism(hub,.246f,.703f,7,enamel,spark);
                Prism(hub+V(0,0,.209f),.103f,.405f,5,silk,light);
                for(int s=-1;s<=1;s+=2)
                {
                    Vector3 On(float x,float y,float z)=>hub+V(x*s,y,z);
                    Quill(On(.088f,-.727f,0),On(1.025f,-.37f,0),On(.757f,.481f,.09f),
                        .132f,.108f,brass,gold,edge,Front,6);
                    Quill(On(.061f,.749f,0),On(.83f,.736f,.024f),On(.821f,.139f,.096f),
                        .106f,.087f,brass,edge,gold,Front,5);
                    Quill(On(.156f,-.401f,.03f),On(.663f,-.003f,.025f),On(.499f,.407f,.035f),
                        .125f,.099f,pine,spark,gold,Front,4);
                    Prism(On(1.108f,0,-.071f),.139f,.395f,5,brass,gold);
                    Prism(On(1.112f,0,.062f),.08f,.219f,4,enamel,light);
                }
            }

            private void Gateway(SkirmishView.Map map,Vector3 center,bool crimson)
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
                    Block(V(i*.509f,0,-.468f),4,0f,new Cut(.648f,.047f,.053f,brass),
                        new Cut(2.738f,.047f,.053f,i%3==0?silk:jade));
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
                SunGate();
                Roof(2.872f,4.897f,1.437f,1.026f,20);
                Block(Vector3.zero,8,.03f,new Cut(3.27f,2.04f,.746f,pine),
                    new Cut(4.19f,2.041f,.742f,enamel),new Cut(4.247f,2.22f,.79f,gold));
                // Blue: wide swept eaves, slim suspended lanterns.
                // Red: a steeper roof flanked by crenellated finials.
                Roof(4.332f,crimson?2.54f:3.37f,1.037f,crimson?1.09f:.74f,12);
                for (int sign=-1;sign<=1;sign+=2)
                {
                    if(crimson)
                    {
                        Block(V(sign*3.38f,0,0),6,.64f,
                            new Cut(3.21f,.31f,.392f,ink),new Cut(3.96f,.32f,.415f,enamel),
                            new Cut(4.07f,.377f,.439f,gold),new Cut(4.46f,.18f,.18f,brass));
                        Prism(V(sign*3.38f,4.52f,0),.171f,.489f,5,silk,gold);
                    }
                    else
                        Quill(V(sign*2.39f,3.55f,0),V(sign*3.22f,3.83f,0),
                            V(sign*4.86f,4.42f,0),.26f,.13f,brass,jade,gold,Up,4);
                    var anchor=V(sign*3.89f,0,.68f);
                    Block(anchor,4,.63f,new Cut(1.42f,.06f,.06f,brass),
                        new Cut(1.72f,.24f,.235f,gold),new Cut(2.34f,.228f,.235f,enamel),
                        new Cut(2.39f,.07f,.07f,gold),new Cut(3.07f,.07f,.07f,gold));
                    int start=mesh.Points.Count;
                    Prism(anchor+Up*2.05f,.33f,.395f,5,silk,light);
                    for(int i=start;i<mesh.Points.Count;i++)mesh.UV[i]=new Vector2(96,.95f);
                }
                Prism(V(0,5.28f,0),.225f,.641f,7,brass,gold);
                for (int s=-1;s<=1;s+=2)
                    Quill(V(0,5.13f,0),V(.754f*s,5.379f,0),V(.961f*s,5.731f,0),
                        .114f,.109f,brass,gold,edge,V(0,0,1));

                var ahead=V(.70710678f,0,.70710678f);
                var side=Vector3.Cross(Up,ahead);
                for (int i=0;i<mesh.Points.Count;i++)
                {
                    var p=mesh.Points[i];
                    if (p.y>2.7f && mesh.UV[i].x<95)
                    {
                        var c=mesh.Colors[i];
                        float strength=Mathf.Clamp01((p.y-2.7f)*1.45f);
                        mesh.Colors[i]=Mix(c,crimson?new Color(.57f,.155f,.105f,c.a):
                            new Color(.092f,.41f,.59f,c.a),.32f*strength);
                    }
                    mesh.Points[i]=center+side*p.x+Up*p.y+ahead*(p.z-back);
                }
            }

            private void Wall(float bound,bool west)
            {
                // Both walls overlap the forest terrace by .15 m at their
                // buried foot. The visible faces stay beyond the map rim.
                Vector3 At(float d) => west ? V(-bound-1.024f,0,-d) : V(-d,0,-bound-1.024f);
                var along=west?V(0,0,-1):V(-1,0,0);
                var inward=west?V(1,0,0):V(0,0,1);
                Cut Rail(float h,float w,float d,Color tint) => west?new Cut(h,d,w,tint):new Cut(h,w,d,tint);
                float origin=bound-9.40f;
                const float length=4.47f;
                var slate=Mix(mortar,pine,.55f);
                for (int i=0;i<2;i++)
                {
                    var mid=At(origin+length*(i+.5f));
                    float h=1.15f+.14f*i;
                    Vector3 Span(float d,float y,float inset) => mid+along*d+Up*y+inward*inset;
                    Block(mid,8,.006f,
                        Rail(-.56f,2.38f,.887f,ink),Rail(.329f,2.38f,.893f,mortar),
                        Rail(.485f,2.38f,.773f,stone),Rail(.52f,2.38f,.747f,limestone),
                        Rail(.584f,2.38f,.671f,slate),Rail(h-.15f,2.383f,.571f,stone),
                        Rail(h-.098f,2.377f,.547f,pine),Rail(h,2.373f,.71f,limestone),
                        Rail(h+.155f,2.36f,.61f,cloud));
                    Block(mid,4,.017f,
                        Rail(h+.138f,2.389f,.423f,slate),Rail(h+.202f,2.388f,.38f,stone));
                    for(int sign=-1;sign<=1;sign+=2)
                    {
                        Quill(Span(1.92f*sign,h+.205f,0),Span(1.22f*sign,h+.34f,.23f),
                            Span(.18f*sign,h+.255f,0),.183f,.078f,brass,gold,edge,Up,2);
                        Quill(Span(1.761f*sign,.88f,.58f),Span(1.407f*sign,.605f,.724f),
                            Span(.17f*sign,.665f,.694f),.092f,.052f,mortar,gilt,cloud,inward,2);
                    }
                    var clasp=Span(0,h+.183f,0);
                    Prism(clasp,.291f,.18f,4,brass,gilt);
                    Prism(clasp+Up*.101f,.169f,.124f,4,enamel,silk);
                }
                for (int i=0;i<3;i++)
                {
                    var at=At(origin+length*i);
                    float h=1.41f+.173f*i;
                    Vector3 P(float x,float y,float z)=>at+along*x+Up*y+inward*z;
                    Block(at,8,.021f,
                        Rail(-.51f,.956f,.954f,ink),Rail(.411f,.948f,.928f,stone),
                        Rail(.57f,.824f,.862f,limestone),Rail(.584f,.733f,.705f,slate),
                        Rail(h-.17f,.691f,.637f,stone),Rail(h-.091f,.699f,.645f,limestone),
                        Rail(h-.031f,.721f,.695f,gilt),Rail(h,.797f,.729f,cloud),
                        Rail(h+.12f,.798f,.721f,limestone),Rail(h+.177f,.693f,.654f,pine),
                        Rail(h+.439f,.57f,.441f,slate),Rail(h+.494f,.489f,.363f,stone));
                    Block(at,4,.059f,
                        Rail(h+.442f,.303f,.323f,brass),Rail(h+.55f,.286f,.293f,gilt),
                        Rail(h+.632f,.204f,.211f,edge));
                    Prism(at+Up*(h+.743f),.149f,.273f,6,enamel,spark);
                    for(int sign=-1;sign<=1;sign+=2)
                        Quill(P(.49f*sign,h+.012f,.51f),P(.316f*sign,h+.458f,.31f),
                            P(.395f*sign,h+.718f,-.21f),.107f,.062f,brass,gold,edge,Up,3);
                    Prism(P(0,.5f+.25f*h,.656f),.153f,.34f,4,brass,gold);
                    Prism(P(0,.5f+.25f*h,.72f),.102f,.262f,4,enamel,silk);
                }
            }

            public int Surround(GameObject root,SkirmishView.Map map,int team,bool gate,Material paint)
            {
                var center=V(-map.core_x,0,-map.core_z);
                if (gate)
                {
                    Gateway(map,center,team==1);
                    Wall(map.half_width,true);
                    Wall(map.half_length,false);
                }
                else Court(map,center,team);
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

        // A broken fan of sunk tiles lies below each intact pedestal.
        // Ground level is -.055 m. No nodes, shadows or colliders per ruin.
        private static void LayFallenTiles(GameObject root,SkirmishView.Map map,Material paint)
        {
            var chips=new LandscapeMesh();
            foreach(var tower in map.towers)
            {
                var center=new Vector3(tower.pos[0],-.012f,tower.pos[1]);
                float r=tower.radius;
                for(int k=0;k<9;k++)
                {
                    if(k==2 || k==6)continue;
                    float a=k*(2*Mathf.PI/9)+.32f*tower.tier;
                    float inset=k%3==0?.33f:.51f;
                    var lo=Polar(center,inset*r,a,0);
                    var hi=Polar(center,.83f*r,a+.04f,.007f);
                    var tip=Polar(center,.78f*r,a+.52f,.002f);
                    var tail=Polar(center,(inset+.08f)*r,a+.49f,-.005f);
                    chips.Quad(lo,hi,tip,tail,JadeInk,JadeBronze);
                    chips.Triangle(hi,Polar(center,.90f*r,a+.17f,0),tip,
                        JadeBronze,k%3==1?JadePale:JadeInk,JadeInk);
                }
            }
            // Low, broken masonry fits under the closed foundation. The
            // removed tower reveals the same cell without spawning debris.
            void Scatter(Vector3 at,float radius,float seed,int count)
            {
                for(int k=0;k<count;k++)
                {
                    float a=k*2f*Mathf.PI/count+seed;
                    var p=Polar(at,radius*(.264f+.043f*(k%3)),a,-.019f);
                    var x=Polar(Vector3.zero,radius*.123f,a+.32f,0f);
                    var z=Polar(Vector3.zero,radius*.086f,a+1.89f,0f);
                    var h=Vector3.up*(.073f+.026f*(k%3));
                    var a1=p-x-z;var b=p-x+z;
                    var c=p+x+z*.55f;var d=p+x-z*.81f;
                    var crest=p-x*.19f-z*.16f+h;
                    var ridge=p+x*.67f+z*.26f+h*.71f;
                    var glaze=k%3==0?JadeBronze:Color.Lerp(JadeInk,JadePale,.46f);
                    chips.Triangle(a1,b,crest,JadeInk,glaze,JadePale);
                    chips.Triangle(b,c,ridge,glaze,JadeInk,glaze);
                    chips.Triangle(b,ridge,crest,glaze,glaze,JadePale);
                    chips.Triangle(c,d,ridge,JadeInk,JadeInk,glaze);
                    chips.Triangle(d,a1,crest,JadeInk,JadeInk,glaze);
                    chips.Triangle(d,crest,ridge,JadeInk,glaze,JadeBronze);
                }
            }
            foreach(var tower in map.towers)
                Scatter(new Vector3(tower.pos[0],0,tower.pos[1]),tower.radius,tower.tier*.32f,6);
            for(int team=0;team<2;team++)
            {
                var core=map.Core(team);
                Scatter(new Vector3(core.X,0,core.Y),map.core_radius,team*.41f,9);
            }
            PersistLandscapeCell(root,"Jade-Fallen-Tiles",chips,paint,false);
        }

        private static Mesh BrokenPedestal()
        {
            var pieces=new LandscapeMesh();
            var coal=new Color(.115f,.144f,.177f);
            var stone=new Color(.413f,.398f,.352f);
            var bronze=new Color(.708f,.479f,.205f);
            // Three chipped courses, with the largest fragments in the
            // centre. Vertices stay within the unit pedestal footprint.
            for(int j=0;j<20;j++)
            {
                float angle=j*2.4f;
                bool cap=j<5;
                float r=cap?.178f:.444f+.13f*(j%3);
                float height=(cap?.238f:.088f)+.036f*(j%4);
                var center=Polar(Vector3.zero,r,angle,0);
                Vector3 Chip(int i,float tier)
                {
                    float reach=(cap?.254f:.19f)*(1f-tier*.207f);
                    return Polar(center,reach,i*1.256637f+angle,
                        Mathf.Lerp(-.074f,height+.067f*Mathf.Sin(i+angle),tier));
                }
                for(int i=0;i<5;i++)
                {
                    var a=Chip(i,1);
                    var b=Chip(i+1,1);
                    var top=(i+j)%5==0?bronze:stone;
                    pieces.Quad(Chip(i,0),Chip(i+1,0),b,a,coal,top);
                    pieces.Triangle(a,b,center+Vector3.up*(height+.044f),top,stone,coal);
                }
            }
            const string label="Jade-Broken-Pedestal";
            var baked=pieces.Build(label);
            string path=Generated+"/"+label+".asset";
            var saved=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(saved==null){AssetDatabase.CreateAsset(baked,path);saved=baked;}
            else{EditorUtility.CopySerialized(baked,saved);Object.DestroyImmediate(baked);}
            return saved;
        }

        private static void BuildJadeFortresses(GameObject root, SkirmishView.Map map,
            SkirmishView view, Material paint)
        {
            view.jadeBankOffsets=JadeBankOffsets();
            LayFallenTiles(root,map,paint);
            view.jadeRubble=BrokenPedestal();
            view.rubblePaint=paint;
            var mechanism=JadeMaterial("JadeSpire");
            mechanism.enableInstancing=true;
            EditorUtility.SetDirty(mechanism);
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
                renderer.sharedMaterial=mechanism;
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
