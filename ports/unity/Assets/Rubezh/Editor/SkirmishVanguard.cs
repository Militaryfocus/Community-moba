using System.Collections.Generic;
using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Each armour set is sculpted directly in the imported nine-bone
        // bind space. Different silhouettes share the same four legacy clips.
        private sealed partial class VanguardForge
        {
            private readonly List<Vector3> pos = new List<Vector3>();
            private readonly List<Color32> dye = new List<Color32>();
            private readonly List<BoneWeight> rig = new List<BoneWeight>();
            private readonly List<int> indices = new List<int>();
            private int bone;
            private readonly int role;
            private readonly Color night = C(0x191932), hide = C(0x42263b), iron = C(0x394467,.57f);
            private readonly Color blueSteel = C(0x7087ac,.56f), silver = C(0xbcd0df,.61f), snow = C(0xf8f2d4,.58f);
            private readonly Color umber = C(0x834326,.56f), gold = C(0xe59a38,.61f), gleam = C(0xffdf83,.67f);
            private readonly Color ink, cloth, hem, fire, white;

            private static Vector3 V(float x,float y,float z) => new Vector3(x,y,z);
            private static Color C(int rgb,float a=.08f) =>
                new Color((rgb>>16)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f,a);

            public VanguardForge(int team,int role)
            {
                this.role=role;
                ink=C(team==0?0x162e72:0x611734);
                cloth=C(team==0?0x1468d7:0xce2434);
                hem=C(team==0?0x41bffa:0xff6149);
                fire=C(team==0?0x20ddff:0xff7822,1);
                white=C(team==0?0xb5ffff:0xffed86,1);
            }

            private readonly struct Cut
            {
                public readonly Vector3 At;
                public readonly float Width,Depth;
                public readonly Color Dye;
                public Cut(Vector3 at,float width,float depth,Color paint)
                { At=at; Width=width; Depth=depth; Dye=paint; }
            }

            private static Cut R(float x,float y,float z,float w,float d,Color c) => new Cut(V(x,y,z),w,d,c);
            private static Cut B(float y,float z,float w,float d,Color c) => R(0,y,z,w,d,c);
            private int Point(Vector3 p,Color c)
            {
                int i=pos.Count;
                pos.Add(p); dye.Add(c); rig.Add(new BoneWeight{boneIndex0=bone,weight0=1f});
                return i;
            }
            private void Face(int a,int b,int c)
            { indices.Add(a); indices.Add(b); indices.Add(c); }

            // Rings travel along the axis. Tapered cross sections may curve
            // in the two transverse directions (e.g. the sloped hood).
            private void Sweep(Vector3 axis,Vector3 across,int n,params Cut[] rows)
            {
                Vector3 v=Vector3.Cross(axis,across).normalized;
                Vector3 u=Vector3.Cross(v,axis).normalized;
                int first=pos.Count;
                for(int r=0;r<rows.Length;r++)
                {
                    var q=rows[r];
                    for(int i=0;i<n;i++)
                    {
                        float a=i*2*Mathf.PI/n;
                        float c=Mathf.Cos(a),s=Mathf.Sin(a);
                        var color=q.Dye;
                        float light=.92f+.08f*c+.045f*s;
                        color.r*=light; color.g*=light; color.b*=light;
                        Point(q.At+u*(q.Width*c)+v*(q.Depth*s),color);
                        if(r==0)continue;
                        int k=first+r*n+i, l=first+r*n+(i+1)%n;
                        Face(k-n,l-n,l); Face(k-n,l,k);
                    }
                }
                int last=first+(rows.Length-1)*n;
                for(int i=1;i<n-1;i++)
                {
                    Face(first,first+i+1,first+i);
                    Face(last,last+i,last+i+1);
                }
            }

            private void Plate(int n,params Cut[] rows) => Sweep(Vector3.up,V(1,0,0),n,rows);
            private void Pin(Vector3 a,Vector3 b,float baseSize,float tipSize,Color start,Color end,int n=6)
            {
                var axis=(b-a).normalized;
                var face=Mathf.Abs(axis.z)>.85f?Vector3.up:V(0,0,1);
                Sweep(axis,face,n,new Cut(a,baseSize,baseSize,start),new Cut(b,tipSize,tipSize,end));
            }
            private void Jewel(Vector3 center,float w,float h,float d,Color shade,Color light)
            {
                Plate(6,new Cut(center-Vector3.up*h,.04f*w,.04f*d,shade),new Cut(center,w,d,light),
                    new Cut(center+Vector3.up*h,.04f*w,.04f*d,light));
            }
            private void Boot(int side)
            {
                float x=.143f*side;
                bone=side>0?5:7;
                Plate(8,R(x,.26f,.005f,.068f,.081f,night),
                    R(x,.45f,-.012f,.106f,.107f,ink),R(x*.78f,.594f,0,.087f,.084f,cloth));
                bone++;
                Plate(8,R(x,.008f,.061f,.109f,.157f,night),R(x,.055f,.065f,.116f,.168f,iron),
                    R(x,.105f,.068f,.108f,.159f,blueSteel),R(x,.155f,-.007f,.085f,.092f,iron),
                    R(x,.21f,0,.098f,.094f,hide),R(x,.275f,0,.102f,.105f,umber),R(x,.307f,0,.106f,.109f,gleam));
                Plate(6,R(x,.176f,.072f,.056f,.032f,iron),R(x,.282f,.081f,.106f,.051f,blueSteel),
                    R(x,.36f,.063f,.074f,.046f,silver),R(x,.383f,.044f,.018f,.012f,gleam));
            }

            private void Cape()
            {
                bone=1;
                // Scalloped double-sided silk, billowing away from the hips.
                const int strips=12;
                for(int r=0;r<5;r++)for(int k=0;k<=strips;k++)
                {
                    float d=k/(float)strips*2-1;
                    float t=r==0?0:r==1?.48f:r==2?.87f:r==3?.92f:1f;
                    float hemLine=(role==1?.235f:.38f)+.155f*d*d+.047f*Mathf.Cos(3*Mathf.PI*d);
                    float wave=.044f*Mathf.Cos(d*Mathf.PI*3);
                    float y=1.03f+(hemLine-1.03f)*t;
                    float z=-.125f-t*(.29f-.103f*d*d)-.055f*Mathf.Sin(t*Mathf.PI)+wave*t;
                    var dye=r==0?ink:r==1?Color.Lerp(cloth,hem,.32f):r==2?cloth:r==3?gleam:ink;
                    float l=.84f-wave*3.8f;
                    dye.r*=l;dye.g*=l;dye.b*=l;
                    int i=Point(V(d*(.16f+.197f*t),y,z),dye);
                    if(k>0&&r>0){Face(i-strips-2,i-strips-1,i);Face(i-strips-2,i,i-1);}
                }
            }
            private void Jack()
            {
                bone=0;
                Plate(12,B(.39f,-.005f,.25f,.184f,ink),B(.425f,-.005f,.25f,.185f,gold),
                    B(.555f,0,.21f,.164f,cloth),B(.625f,0,.194f,.143f,ink));
                bone=1;
                Plate(12,B(.566f,0,.19f,.15f,hide),B(.652f,0,.21f,.16f,iron),
                    B(.788f,0,.238f,.18f,ink),B(.945f,-.012f,.286f,.192f,cloth),
                    B(1.005f,0,.241f,.16f,hem),B(1.07f,0,.159f,.132f,night));
                Plate(10,B(.57f,0,.205f,.171f,hide),B(.604f,0,.215f,.176f,umber),
                    B(.657f,0,.22f,.178f,gold),B(.672f,0,.219f,.176f,gleam));
                Plate(8,B(.532f,.17f,.023f,.019f,umber),B(.63f,.172f,.078f,.033f,gold),
                    B(.694f,.171f,.02f,.017f,gleam));
                Jewel(V(0,.633f,.204f),.036f,.056f,.022f,ink,fire);
                Plate(10,B(.681f,.079f,.067f,.112f,iron),B(.805f,.068f,.204f,.138f,blueSteel),
                    B(.931f,.048f,.255f,.146f,role==1?cloth:silver),B(.994f,.043f,.205f,.123f,snow));
                for(int s=-1;s<=1;s+=2)
                    Pin(V(0,.758f,.2f),V(.23f*s,.975f,.118f),.019f,.044f,umber,gleam,5);
                Plate(12,B(.962f,0,.212f,.184f,ink),B(1.013f,0,.254f,.202f,cloth),B(1.081f,0,.213f,.177f,hem));
                Jewel(V(0,.931f,.204f),.057f,.095f,.035f,gold,gleam);
                Jewel(V(0,.933f,.232f),.031f,.062f,.022f,fire,white);
                if(role!=2)Cape();
            }

            private void Arms(int s)
            {
                bone=s>0?3:4;
                float x=s*.294f;
                Plate(8,R(x,.635f,.113f,.072f,.078f,night),R(x,.783f,.016f,.105f,.109f,hide),
                    R(x*.963f,.927f,-.01f,.106f,.113f,iron),R(x*.87f,1.027f,0,.096f,.089f,ink));
                Plate(8,R(x,.594f,.153f,.098f,.092f,iron),R(x,.655f,.133f,.105f,.1f,blueSteel),
                    R(x,.679f,.12f,.1f,.098f,gleam),R(x,.78f,.045f,.118f,.116f,iron),
                    R(x,.809f,.025f,.113f,.115f,gold));
                Plate(8,R(x,.515f,.178f,.046f,.06f,night),R(x,.564f,.181f,.085f,.108f,hide),
                    R(x,.626f,.168f,.086f,.11f,iron),R(x,.652f,.157f,.069f,.071f,blueSteel));
                // Keep infantry below the tanks' wide shoulder silhouette.
                float shoulder=role==2?.171f:role==0?.126f:.118f;
                Plate(10,R(x,.868f,0,shoulder,.14f,iron),R(x,.913f,0,shoulder+.015f,.159f,gold),
                    R(x,1f,0,shoulder,.144f,blueSteel),R(x*.957f,1.07f,0,shoulder*.81f,.126f,silver),
                    R(x*.85f,1.105f,0,shoulder*.48f,.075f,snow));
                Plate(8,R(x,.945f,.004f,shoulder+.015f,.159f,ink),R(x,1.015f,0,shoulder+.012f,.154f,cloth),
                    R(x*.919f,1.079f,0,shoulder*.87f,.137f,hem),R(x*.88f,1.128f,0,shoulder*.36f,.083f,gleam));
                if(role==2)Pin(V(x,.997f,0),V(x*1.684f,1.175f,-.068f),.085f,.009f,gold,gleam,5);
            }

            private void Helm()
            {
                bone=2;
                // Face mask sits inside the lip of the helmet, rather than a
                // lit face texture; the narrow eye slits remain legible above.
                Plate(12,B(1.034f,.028f,.117f,.124f,ink),B(1.121f,.054f,.183f,.162f,night),
                    B(1.232f,.045f,.194f,.181f,night),B(1.326f,.012f,.167f,.156f,iron));
                for(int s=-1;s<=1;s+=2)
                {
                    Pin(V(s*.037f,1.161f,.216f),V(s*.123f,1.208f,.183f),.014f,.024f,white,fire,5);
                    Pin(V(s*.112f,1.055f,.134f),V(s*.189f,1.245f,.097f),.045f,.073f,ink,silver,5);
                }
                if(role==1)
                {
                    Plate(12,B(1.037f,-.062f,.261f,.172f,ink),B(1.185f,-.054f,.25f,.19f,cloth),
                        B(1.248f,-.007f,.254f,.273f,hem),B(1.27f,-.013f,.245f,.276f,gleam),
                        B(1.301f,-.023f,.229f,.237f,cloth),B(1.445f,-.111f,.18f,.182f,cloth),
                        B(1.528f,-.218f,.126f,.13f,hem),B(1.571f,-.355f,.03f,.043f,ink));
                    Jewel(V(0,1.271f,.252f),.061f,.102f,.035f,gold,gleam);
                    Jewel(V(0,1.285f,.273f),.037f,.068f,.026f,fire,white);
                    for(int s=-1;s<=1;s+=2)
                    {
                        Pin(V(s*.149f,1.257f,.141f),V(s*.314f,1.503f,-.172f),.069f,.006f,gold,gleam,5);
                        Pin(V(s*.183f,1.215f,.094f),V(s*.313f,1.364f,-.208f),.041f,.005f,cloth,hem,5);
                    }
                }
                else
                {
                    Plate(14,B(1.218f,0,.225f,.244f,umber),B(1.254f,.003f,.241f,.25f,gleam),
                        B(1.265f,.003f,.23f,.25f,gold),B(1.334f,-.005f,.213f,.219f,cloth),
                        B(1.394f,-.009f,.159f,.159f,role==2?blueSteel:hem),B(1.436f,-.012f,.078f,.08f,snow));
                    Pin(V(0,1.088f,.211f),V(0,1.329f,.226f),.02f,.043f,gold,snow,6);
                    if(role==0)
                    {
                        // Folded crest sweeps back, with a bright median vein.
                        Pin(V(0,1.388f,-.016f),V(0,1.47f,-.016f),.103f,.061f,umber,gleam,8);
                        Sweep(V(0,0,-1),V(1,0,0),8,
                            R(0,1.435f,.07f,.025f,.016f,ink),R(0,1.511f,.005f,.065f,.087f,hem),
                            R(0,1.51f,-.13f,.073f,.106f,cloth),R(0,1.393f,-.286f,.06f,.091f,cloth),
                            R(0,1.246f,-.45f,.008f,.018f,hem));
                        for(int s=-1;s<=1;s+=2)
                            Pin(V(.132f*s,1.271f,.127f),V(.203f*s,1.421f,-.195f),.047f,.012f,silver,snow,5);
                    }
                    else
                    {
                        Plate(8,B(1.429f,-.011f,.097f,.094f,gold),B(1.469f,-.011f,.078f,.074f,gleam));
                        for(int s=-1;s<=1;s+=2)
                        {
                            Pin(V(s*.176f,1.265f,0),V(s*.297f,1.399f,-.068f),.065f,.045f,gold,silver);
                            Pin(V(s*.297f,1.399f,-.068f),V(s*.25f,1.502f,-.147f),.047f,.009f,silver,snow);
                            Pin(V(s*.068f,1.052f,.174f),V(s*.049f,1.153f,.223f),.015f,.011f,blueSteel,silver,5);
                        }
                    }
                }
            }

            // A steel gorget and two swept guard ridges draw the eye
            // towards the slit. The three roles have different silhouettes
            // from above, even with no coloured marker over the unit.
            private void Heraldry()
            {
                bone=2;
                for(int s=-1;s<=1;s+=2)
                {
                    Pin(V(s*.013f,1.182f,.224f),V(s*.147f,1.224f,.19f),.011f,.021f,ink,gold,5);
                    Pin(V(s*.035f,1.082f,.197f),V(s*.117f,1.151f,.175f),.021f,.024f,
                        role==1?cloth:blueSteel,role==1?hem:silver,5);
                    Jewel(V(s*.149f,1.167f,.162f),.025f,.034f,.028f,gold,gleam);
                    if(role==0)
                    {
                        Pin(V(s*.045f,1.422f,-.015f),V(s*.071f,1.506f,-.166f),
                            .045f,.021f,ink,gleam,5);
                        Pin(V(s*.071f,1.506f,-.166f),V(s*.046f,1.293f,-.42f),
                            .026f,.008f,gleam,hem,5);
                    }
                    if(role==1)
                    {
                        Pin(V(s*.062f,1.279f,.211f),V(s*.136f,1.378f,.131f),.012f,.02f,gold,gleam,5);
                        Pin(V(s*.136f,1.378f,.131f),V(s*.063f,1.509f,-.154f),.021f,.012f,gleam,gold,5);
                    }
                }
                for(int s=-1;s<=1;s+=2)
                {
                    bone=s<0?4:3;
                    var shoulder=V(.269f*s,.998f,.148f);
                    Jewel(shoulder,.059f,.077f,.044f,ink,gleam);
                    Jewel(shoulder+V(0,.004f,.035f),.03f,.043f,.022f,cloth,hem);
                    if(role==2)
                    {
                        for(int j=0;j<3;j++)
                        {
                            float z=.096f*j-.098f;
                            Pin(V(.319f*s,1.043f,z),V((.474f-.036f*j)*s,1.138f-.026f*j,z-.047f),
                                .041f,.008f,blueSteel,silver,5);
                        }
                    }
                    else if(role==1)
                    {
                        Pin(shoulder,shoulder+V(.117f*s,.111f,-.178f),.053f,.009f,cloth,hem,5);
                        Pin(shoulder,shoulder+V(.085f*s,.188f,-.118f),.035f,.008f,ink,gleam,5);
                    }
                    else
                    {
                        Pin(shoulder,shoulder+V(.101f*s,-.067f,-.026f),.023f,.017f,gold,gleam,5);
                    }
                }
            }

            private void Infantry()
            {
                bone=3;
                // Convex kite shield with a recessed enamel face.
                Plate(6,R(.316f,.349f,.307f,.015f,.021f,umber),R(.318f,.628f,.315f,.194f,.086f,gold),
                    R(.322f,.818f,.309f,.204f,.074f,gleam),R(.321f,.951f,.306f,.027f,.027f,gold));
                Plate(6,R(.316f,.412f,.334f,.011f,.028f,ink),R(.318f,.638f,.341f,.164f,.088f,cloth),
                    R(.322f,.796f,.334f,.172f,.077f,hem),R(.321f,.90f,.33f,.027f,.024f,ink));
                // The guard carries a single chevron, not Granit's large gem.
                for(int s=-1;s<=1;s+=2)
                {
                    Pin(V(.319f,.538f,.414f),V(.319f+.142f*s,.739f,.393f),.025f,.032f,gold,gleam,5);
                    Pin(V(.319f,.641f,.443f),V(.319f+.105f*s,.793f,.414f),.015f,.019f,silver,snow,5);
                }
                Jewel(V(.319f,.752f,.443f),.025f,.041f,.018f,ink,fire);
                bone=4;
                Pin(V(-.257f,.423f,.164f),V(-.343f,.736f,.226f),.035f,.03f,hide,gold,8);
                Pin(V(-.464f,.655f,.229f),V(-.208f,.738f,.229f),.03f,.022f,gleam,gold);
                Plate(4,R(-.335f,.701f,.224f,.046f,.024f,iron),R(-.417f,.908f,.244f,.075f,.032f,blueSteel),
                    R(-.483f,1.095f,.233f,.097f,.035f,silver),R(-.467f,1.286f,.207f,.005f,.003f,snow));
                Pin(V(-.341f,.705f,.252f),V(-.479f,1.114f,.267f),.015f,.006f,cloth,fire,4);
            }

            private void Channeler()
            {
                bone=4;
                Pin(V(-.281f,.224f,.143f),V(-.442f,1.117f,.216f),.028f,.04f,ink,gold,8);
                Jewel(V(-.287f,.257f,.146f),.04f,.071f,.04f,umber,gleam);
                Jewel(V(-.442f,1.12f,.215f),.064f,.109f,.068f,gold,gleam);
                for(int s=-1;s<=1;s+=2)
                {
                    Pin(V(-.439f,1.108f,.215f),V(-.458f+s*.114f,1.219f,.227f),.043f,.031f,umber,gleam);
                    Pin(V(-.458f+s*.114f,1.219f,.227f),V(-.494f+s*.089f,1.384f,.229f),.031f,.005f,gold,snow);
                }
                Jewel(V(-.475f,1.274f,.23f),.072f,.131f,.074f,cloth,fire);
                Jewel(V(-.475f,1.286f,.276f),.035f,.071f,.051f,fire,white);
                // Open fork at the top and two wing tips mark the ranged unit.
                for(int s=-1;s<=1;s+=2)
                {
                    Pin(V(-.458f+s*.114f,1.219f,.227f),V(-.494f+s*.162f,1.349f,.189f),.031f,.007f,cloth,hem,5);
                    Pin(V(-.458f+s*.111f,1.238f,.217f),V(-.494f+s*.106f,1.462f,.195f),.021f,.005f,hem,snow,5);
                }
                bone=3;
                Plate(8,R(.324f,.527f,.236f,.075f,.079f,umber),R(.324f,.585f,.236f,.109f,.123f,gleam));
                Jewel(V(.324f,.704f,.259f),.087f,.117f,.087f,cloth,fire);
            }

            private void Siege()
            {
                bone=1;
                // Split bronze heat vents turn a small back view into a
                // broad, unmistakable artillery silhouette.
                for(int s=-1;s<=1;s+=2)
                {
                    float x=.145f*s;
                    Plate(8,R(x,.689f,-.2f,.098f,.084f,iron),R(x,1f,-.214f,.119f,.111f,blueSteel),
                        R(x,1.104f,-.236f,.113f,.105f,cloth),R(x,1.186f,-.265f,.141f,.127f,gold),
                        R(x,1.199f,-.269f,.141f,.13f,gleam),R(x,1.202f,-.269f,.108f,.096f,night));
                    Jewel(V(x,1.207f,-.269f),.059f,.061f,.053f,fire,white);
                }
                bone=4;
                var axis=V(0,0,1);
                var side=V(1,0,0);
                Sweep(axis,side,10,R(-.33f,.628f,-.214f,.064f,.064f,gold),
                    R(-.33f,.628f,-.136f,.147f,.147f,iron),R(-.33f,.628f,.04f,.173f,.17f,cloth),
                    R(-.33f,.628f,.126f,.177f,.177f,gleam),R(-.33f,.628f,.192f,.15f,.15f,iron),
                    R(-.33f,.628f,.431f,.14f,.14f,blueSteel),R(-.33f,.628f,.448f,.173f,.173f,gold),
                    R(-.33f,.628f,.559f,.176f,.176f,gleam),R(-.33f,.628f,.562f,.143f,.143f,night));
                Sweep(axis,side,10,R(-.33f,.628f,.56f,.093f,.093f,iron),
                    R(-.33f,.628f,.571f,.081f,.081f,fire),R(-.33f,.628f,.574f,.05f,.05f,white));
                for(int s=-1;s<=1;s+=2)
                {
                    Pin(V(-.33f+s*.119f,.726f,.151f),V(-.33f+s*.119f,.726f,.451f),.018f,.021f,gold,gleam);
                    for(int i=0;i<3;i++)
                    {
                        float z=.213f+i*.079f;
                        Pin(V(-.33f+s*.074f,.736f,z),V(-.33f+s*.061f,.818f,z-.029f),.027f,.012f,iron,fire,5);
                    }
                }
                bone=3;
                Plate(8,R(.312f,.488f,.185f,.08f,.09f,night),R(.312f,.549f,.175f,.154f,.152f,iron),
                    R(.312f,.65f,.099f,.156f,.164f,blueSteel),R(.312f,.71f,.083f,.147f,.155f,gold));
                for(int i=0;i<3;i++)
                    Pin(V(.245f+i*.067f,.584f,.252f),V(.245f+i*.067f,.557f,.378f),.042f,.008f,blueSteel,snow);
            }

            public Mesh Forge(string name,Matrix4x4[] poses)
            {
                Boot(-1); Boot(1); Jack(); Arms(-1); Arms(1); Helm(); Heraldry();
                if(role==0)Infantry(); else if(role==1)Channeler(); else Siege();
                Procession();
                if(poses.Length!=9 || indices.Count/3>4200)
                    throw new BuildFailedException("Vanguard rig or geometry budget exceeded for "+name);
                var mesh=new Mesh{name=name};
                mesh.SetVertices(pos);
                mesh.SetTriangles(indices,0);
                mesh.bindposes=poses;
                mesh.boneWeights=rig.ToArray();
                mesh.RecalculateNormals();
                var colours=dye.ToArray();
                PaintDepth(pos.ToArray(),mesh.normals,colours,indices.ToArray());
                mesh.colors32=colours;
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        // The seven colour-only GLBs have 10–22 material sections each.
        // Transfer their paints to the skin once in the editor. The two
        // textured hero rigs keep their authored PBR atlases and LODs.
        private static Mesh VanguardHero(string id,SkinnedMeshRenderer skin)
        {
            var source=skin.sharedMesh;
            var materials=skin.sharedMaterials;
            var bind=source.bindposes;
            var weight=source.boneWeights;
            var p=source.vertices;
            var normals=source.normals;
            if(source.blendShapeCount!=0 || p.Length==0 || p.Length!=weight.Length || p.Length!=normals.Length ||
                skin.bones.Length!=bind.Length || materials.Length!=source.subMeshCount)
                throw new BuildFailedException("Unexpected hero skin layout "+id);

            var bones=skin.bones;
            int head=System.Array.FindIndex(bones,t=>t!=null&&t.name=="Head");
            if(head<0)throw new BuildFailedException("Missing head joint "+id);
            // Silhouette work is anchored to the imported grip and joint
            // pivots, so hands, weapon sockets and animation paths stay put.
            var names=System.Array.ConvertAll(bones,t=>t.name);
            var pivots=System.Array.ConvertAll(bind,b=>b.inverse.MultiplyPoint3x4(Vector3.zero));
            int bow=System.Array.IndexOf(names,"Bow"),core=System.Array.IndexOf(names,"Core");
            for(int i=0;i<p.Length;i++)
            {
                int joint=weight[i].boneIndex0;
                var name=names[joint];
                var pivot=pivots[joint];
                float x,y,z;
                switch(name)
                {
                    case "Head":
                        float width=id=="gorn"?.126f:id=="lada"?.061f:.104f;
                        x=z=width*Mathf.Clamp01((p[i].y-pivot.y+.02f)/.12f);
                        y=0; break;
                    case "Upper.L": case "Upper.R":
                        // Keep the edge at the elbow fixed.
                        float volume=id=="gorn"||id=="tikhon"?.155f:
                            id=="lada"&&name=="Upper.L"?.14f:.08f;
                        x=z=volume*Mathf.Clamp01((p[i].y-pivot.y+.17f)/.18f);
                        y=x*.58f; break;
                    case "Hammer": x=z=.16f; y=.092f; break;
                    case "Claw.L": case "Claw.R": x=y=.19f; z=.125f; break;
                    case "Astrolabe": case "Core":
                        if(core>=0)pivot=pivots[core];
                        x=y=z=.16f; break;
                    case "Bow": case "BowDraw":
                        if(bow>=0)pivot=pivots[bow];
                        x=z=.22f; y=0; break;
                    case "Staff": x=z=id=="omela"?.086f:.23f; y=0; break;
                    case "Lantern": case "Seed": x=y=z=.17f; break;
                    case "CapeTop": case "CapeHem": case "Mantle": case "MantleHem":
                        x=.145f*Mathf.Clamp01((1.42f-p[i].y)/.47f);
                        y=z=0; break;
                    default: continue;
                }
                var d=p[i]-pivot;
                p[i]+=new Vector3(x*d.x,y*d.y,z*d.z);
                var n=normals[i];
                normals[i]=new Vector3(n.x/(1+x),n.y/(1+y),n.z/(1+z)).normalized;
            }

            var colors=new Color32[p.Length];
            var triangles=new List<int>();
            var owner=new int[p.Length];
            for(int j=0;j<materials.Length;j++)
            {
                var mat=materials[j];
                if(mat==null||!mat.HasProperty("baseColorFactor"))
                    throw new BuildFailedException("Missing hero dye "+id);
                var color=mat.GetColor("baseColorFactor");
                float metal=mat.HasProperty("metallicFactor")?mat.GetFloat("metallicFactor"):0;
                Color light=mat.HasProperty("emissiveFactor")?mat.GetColor("emissiveFactor"):Color.black;
                float glow=Mathf.Max(light.r,Mathf.Max(light.g,light.b));
                string label=mat.name.ToLowerInvariant();
                if(label.Contains("gold")||label.Contains("brass")||label.Contains("bronze")||
                   label.Contains("steel")||label.Contains("edge")||label.Contains("silver")||
                   label.Contains("copper")||label.Contains("iron"))
                    metal=Mathf.Max(.76f,metal);
                if(label.Contains("stormglass")||label.Contains("thunder heart")||label.Contains("ember")||
                   label.Contains("jade glass")||label.Contains("toxic seed")||label.Contains("piping")||
                   label.Contains("lantern amber")||label.Contains("citrine"))
                    glow=Mathf.Max(glow,.76f);
                float alpha=glow>.06f?.99f:Mathf.Lerp(.08f,.69f,metal);
                float luminance=color.r*.23f+color.g*.65f+color.b*.12f;
                var indices=source.GetTriangles(j);
                triangles.AddRange(indices);
                foreach(int i in indices)
                {
                    if(owner[i]==j+1)continue;
                    if(owner[i]!=0)throw new BuildFailedException("Overlapping hero paints "+id);
                    owner[i]=j+1;
                    float high=Mathf.Clamp01(p[i].y/1.76f);
                    float up=Mathf.Clamp01(.5f+.5f*normals[i].y);
                    float bounce=.77f+.21f*high+.18f*up;
                    float cold=.032f*(1-up);
                    float sheen=(.03f+.084f*metal)*up*up*high;
                    float sat=1.17f-.12f*metal;
                    float Tone(float t)=>Mathf.Clamp01((luminance+(t-luminance)*sat)*bounce+sheen);
                    var pigment=new Color(Tone(color.r)+.024f*high,Tone(color.g)+cold*.55f,Tone(color.b)+cold,alpha);
                    // Warm cheeks and a cool lower jaw on exposed skin only.
                    // Exclude the new metal plates, cloth and luminous inlays.
                    if(weight[i].boneIndex0==head && alpha<.18f && color.r>color.g*1.17f &&
                        color.r>color.b*1.18f && p[i].z>.03f)
                    {
                        float dx=(Mathf.Abs(p[i].x)-.056f)/.041f;
                        float dy=(p[i].y-1.566f)/.025f;
                        float cheek=Mathf.Clamp01(1f-dx*dx-dy*dy);
                        float jaw=Mathf.Clamp01((1.53f-p[i].y)*20f);
                        pigment.r+=.064f*cheek-.051f*jaw;
                        pigment.g-=.042f*cheek+.038f*jaw;
                        pigment.b+=.011f*cheek+.017f*jaw;
                    }
                    colors[i]=pigment;
                }
            }
            if(triangles.Count==0||System.Array.IndexOf(owner,0)>=0)
                throw new BuildFailedException("Incomplete hero paint "+id);
            var baked=new Mesh{name="Vanguard-"+id,indexFormat=source.indexFormat};
            new Regalia(names,p,normals,colors,weight,triangles).Fit(id,baked,bind);
            return baked;
        }

        // Veya and Klin have a rigid 32-swatch skin. Keep the original bind
        // matrices, grip, bow, blades and cloth weights. Replace the head as a
        // whole to avoid drawing another face over the old planar features.
        private static Mesh ForgeDuelist(string id,SkinnedMeshRenderer skin)
        {
            var source=skin.sharedMesh;
            var joints=System.Array.ConvertAll(skin.bones,t=>t.name);
            int head=System.Array.IndexOf(joints,"Head");
            var p=source.vertices;
            var normals=source.normals;
            var uv=source.uv;
            var weights=source.boneWeights;
            if(head<0 || source.subMeshCount!=1 || source.blendShapeCount!=0 ||
               p.Length!=weights.Length || p.Length!=uv.Length || normals.Length!=p.Length ||
               source.bindposes.Length!=joints.Length)
                throw new BuildFailedException("Duelist requires the original palette skin: "+id);

            var map=new int[p.Length];
            var colors=new Color32[p.Length];
            int count=0;
            for(int i=0;i<p.Length;i++)
            {
                if(weights[i].weight0<.999f)
                    throw new BuildFailedException("Duelist requires rigid weights: "+id);
                if(weights[i].boneIndex0==head){map[i]=-1;continue;}
                map[i]=count;
                p[count]=p[i];normals[count]=normals[i];weights[count]=weights[i];
                int index=Mathf.FloorToInt(uv[i].x*32f);
                colors[count]=DuelistEnamel(index,p[i],normals[i],id=="veya");
                count++;
            }
            var input=source.triangles;
            var indices=new List<int>(input.Length);
            for(int i=0;i<input.Length;i+=3)
            {
                int a=map[input[i]],b=map[input[i+1]],c=map[input[i+2]];
                if(a<0&&b<0&&c<0)continue;
                if(a<0||b<0||c<0)throw new BuildFailedException("Mixed neck seam "+id);
                indices.Add(a);indices.Add(b);indices.Add(c);
            }
            if(count==0 || count==p.Length || indices.Count==0)
                throw new BuildFailedException("Empty duelist body or head "+id);
            System.Array.Resize(ref p,count);
            System.Array.Resize(ref normals,count);
            System.Array.Resize(ref colors,count);
            System.Array.Resize(ref weights,count);
            var mesh=new Mesh{name="Vanguard-"+id,indexFormat=source.indexFormat};
            new Regalia(joints,p,normals,colors,weights,indices).Fit(id,mesh,source.bindposes);
            return mesh;
        }

        // Palette indices belong to the imported GLBs. Encode surface response
        // in alpha so the armour, scarf and light cores can share a draw call.
        private static Color32 DuelistEnamel(int slot,Vector3 p,Vector3 n,bool sun)
        {
            int rgb=slot switch
            {
                0=>0x191829,1=>0x42263b,2=>0xc38540,3=>0xffdc8c,
                5=>0xe7a070,6=>0xffdbac,8=>0x805034,9=>0x253552,
                10=>0x849ab8,11=>0xdbebf4,12=>0x79faff,13=>0x238b94,
                14=>0x12435a,15=>0x682138,16=>0xbb2236,17=>0xf54038,
                _=>throw new BuildFailedException("Unknown duelist pigment "+slot)
            };
            bool metal=slot==2||slot==3||slot==9||slot==10||slot==11;
            float grade=slot==12||(!sun&&slot==17)?.96f:metal?.59f:.08f;
            float light=.76f+.18f*Mathf.Clamp01(p.y/1.53f)+.13f*n.y;
            float warm=Mathf.Max(0,n.y)*.055f;
            return new Color(((rgb>>16)&255)*light/255f+warm,((rgb>>8)&255)*light/255f+warm*.65f,
                (rgb&255)*light/255f+(1f-n.y)*.026f,grade);
        }

        private static Mesh SaveVanguardMesh(Mesh baked)
        {
            // CopySerialized on an existing skinned Mesh can retain the old
            // vertex stream while replacing the submesh and index buffer.
            // Write a complete generated asset before rebuilding its prefab.
            const string folder=Generated+"/VanguardMeshes";
            if(!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(Generated,"VanguardMeshes");
            var path=folder+"/"+baked.name+".asset";
            int count=baked.vertexCount,shapes=baked.blendShapeCount;
            uint indices=baked.GetIndexCount(0);
            AssetDatabase.CreateAsset(baked,path);
            var saved=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(saved==null || saved.vertexCount!=count || saved.subMeshCount!=1 ||
                saved.blendShapeCount!=shapes ||
                saved.GetIndexCount(0)!=indices || saved.colors32.Length!=count ||
                saved.boneWeights.Length!=count || saved.normals.Length!=count ||
                System.Array.Exists(saved.triangles,index=>index<0 || index>=count))
                throw new BuildFailedException("Incomplete skinned mesh "+path);
            for(int i=0;i<shapes;i++)
            {
                if(saved.GetBlendShapeFrameCount(i)!=1 || saved.GetBlendShapeFrameWeight(i,0)!=100f)
                    throw new BuildFailedException("Incomplete expression "+path);
            }
            return saved;
        }

        private static GameObject VanguardModel(GameObject source,Mesh mesh,Material dye,int clips)
        {
            // Clone the full model hierarchy. All motion paths and legacy
            // clip references are carried through from the imported model.
            var actor=Object.Instantiate(source);
            try
            {
                actor.name=source.name;
                var skin=actor.GetComponentInChildren<SkinnedMeshRenderer>(true);
                skin.sharedMesh=mesh;
                skin.sharedMaterials=new[]{dye};
                var bounds=skin.localBounds;
                bounds.Expand(clips==4?1.38f:.86f);
                skin.localBounds=bounds;
                var path=Generated+"/"+mesh.name+".prefab";
                var result=PrefabUtility.SaveAsPrefabAsset(actor,path);
                if(result==null)throw new BuildFailedException("Cannot save "+path);
                var anim=result.GetComponentInChildren<Animation>(true);
                var check=result.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if(anim==null||anim.GetClipCount()!=clips||check==null||check.sharedMesh!=mesh||
                   check.sharedMaterial!=dye||check.bones.Length!=mesh.bindposes.Length||
                   System.Array.Exists(check.bones,t=>t==null))
                    throw new BuildFailedException("Invalid animated armour "+path);
                return result;
            }
            finally { Object.DestroyImmediate(actor); }
        }

        private static void BuildVanguard(SkirmishView view,string[] roster)
        {
            var dye=JadeMaterial("Vanguard");
            var built=new Dictionary<string,GameObject>();
            for(int i=0;i<roster.Length;i++)
            {
                string id=roster[i];
                // Leave the two painted PBR heroes and Granit's four LODs intact.
                bool duelist=id=="veya" || id=="klin";
                if(!duelist && id is not ("iskra" or "lada" or "strizh" or "mgla" or "tikhon" or "omela" or "gorn"))continue;
                if(!built.TryGetValue(id,out var model))
                {
                    var src=view.avatars[i];
                    var skin=src.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    var mesh=SaveVanguardMesh(duelist?ForgeDuelist(id,skin):VanguardHero(id,skin));
                    model=VanguardModel(src,mesh,dye,8);
                    built.Add(id,model);
                }
                view.avatars[i]=model;
            }
            FitFinery(view,roster,dye);
            view.vanguardArmor=new Mesh[6];
            string[] joints={"Root","Chest","Head","Arm.L","Arm.R","Leg.L","Shin.L","Leg.R","Shin.R"};
            for(int team=0;team<2;team++)
            {
                var src=view.creepPrefabs[team];
                var skin=src.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var bones=skin.bones;
                if(bones.Length!=joints.Length)throw new BuildFailedException("Vanguard joint count");
                for(int i=0;i<bones.Length;i++)
                    if(bones[i]==null||bones[i].name!=joints[i])throw new BuildFailedException("Vanguard expected "+joints[i]);
                for(int role=0;role<3;role++)
                {
                    var mesh=new VanguardForge(team,role).Forge($"Vanguard-{team}-{role}",skin.sharedMesh.bindposes);
                    view.vanguardArmor[team*3+role]=SaveVanguardMesh(mesh);
                }
                view.creepPrefabs[team]=VanguardModel(src,view.vanguardArmor[team*3],dye,4);
            }
            Debug.Log($"VANGUARD_OK heroes={built.Count} waveShells={view.vanguardArmor.Length}");
        }
    }
}
