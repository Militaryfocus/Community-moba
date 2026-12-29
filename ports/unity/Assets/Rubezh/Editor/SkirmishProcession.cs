using Rubezh.Preview;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private sealed partial class VanguardForge
        {
            // A folded blade with a light-facing ridge. Unlike a billboard
            // this has a second set of facets on the rear, so the two armies
            // remain equally legible when marching in opposite directions.
            private void ParadeBlade(Vector3 start,Vector3 tip,Vector3 width,Color trim)
            {
                var joint=Vector3.Lerp(start,tip,.41f);
                var normal=Vector3.Cross(tip-start,width).normalized*.036f;
                int a=Point(start,ink);
                int b=Point(joint-width,cloth);
                int c=Point(tip,trim);
                int d=Point(joint+width,hem);
                int front=Point(joint+normal,gleam);
                int back=Point(joint-normal,gold);
                Face(a,b,front);Face(b,c,front);Face(c,d,front);Face(d,a,front);
                Face(a,back,b);Face(b,back,c);Face(c,back,d);Face(d,back,a);
            }

            private void RegimentalCrest(int sign)
            {
                bone=2;
                float s=sign;
                if(role==0)
                {
                    // A tall fork curves backwards into the infantry's
                    // horsehair plume. On the shield a grip of three leaves.
                    ParadeBlade(V(.089f*s,1.323f,.014f),V(.197f*s,1.669f,-.248f),
                        V(.059f*s,.008f,.032f),snow);
                    Pin(V(.135f*s,1.381f,.011f),V(.197f*s,1.533f,-.066f),.018f,.006f,gold,gleam,5);
                    bone=3;
                    for(int j=0;j<3;j++)
                    {
                        float x=.319f+s*.039f*j;
                        ParadeBlade(V(x,.638f,.438f),V(x+.112f*s,.917f-.049f*j,.42f-.03f*j),
                            V(.031f*s,-.022f,.016f),j==0?snow:gleam);
                    }
                }
                else if(role==1)
                {
                    // A fan of folded feathers trails behind the staff.
                    for(int j=0;j<4;j++)
                        ParadeBlade(V(.116f*s,1.205f,-.046f),V((.18f+.061f*j)*s,
                            1.49f-.087f*j,-.396f+.025f*j),V(.048f*s,.033f,.006f),j%2==0?white:gleam);
                    bone=4;
                    var claw=V(-.458f+s*.114f,1.219f,.227f);
                    Pin(claw,claw+V(s*.077f,-.265f,-.028f),.021f,.01f,gold,hem,5);
                    Jewel(claw+V(s*.077f,-.265f,-.028f),.043f,.068f,.039f,hem,white);
                }
                else
                {
                    // Four folded fins and an external pressure rail along
                    // the gun turn even with the weapon's skinned joint.
                    bone=4;
                    for(int j=0;j<4;j++)
                        ParadeBlade(V(-.33f+.112f*s,.691f,.232f+j*.081f),
                            V(-.33f+.222f*s,.838f,.112f+j*.081f),V(.021f*s,-.037f,.042f),silver);
                    Pin(V(-.33f+.145f*s,.63f,.107f),V(-.33f+.167f*s,.63f,.522f),
                        .029f,.019f,iron,gleam,6);
                    bone=1;
                    Pin(V(.142f*s,1.039f,-.298f),V(.241f*s,1.307f,-.37f),.051f,.017f,iron,gold,6);
                    Jewel(V(.244f*s,1.312f,-.367f),.037f,.055f,.041f,fire,white);
                }
            }

            // The six shells use the original skeleton and all four clips.
            // Fine stitching goes on the chest, not on the swinging arms.
            private void Procession()
            {
                bone=1;
                for(int s=-1;s<=1;s+=2)
                {
                    RegimentalCrest(s);
                    bone=1;
                    Pin(V(.052f*s,.514f,.169f),V(.213f*s,.794f,.134f),.027f,.033f,umber,gold,5);
                    for(int i=0;i<3;i++)
                    {
                        float t=i*.07f;
                        Jewel(V(s*(.087f+t*.57f),.578f+t,.186f-t*.12f),.017f,.018f,.012f,ink,gleam);
                    }
                    if(role==0)
                    {
                        bone=3;
                        Pin(V(.318f+s*.138f,.787f,.395f),V(.318f+s*.061f,.873f,.358f),.016f,.009f,gleam,hem,5);
                        bone=4;
                        Pin(V(-.422f+s*.041f,.928f,.259f),V(-.467f,1.235f,.225f),.011f,.004f,snow,gleam,5);
                    }
                    else if(role==1)
                    {
                        bone=4;
                        for(int i=0;i<3;i++)
                        {
                            float t=i*.049f;
                            Pin(V(-.425f+s*(.067f+t*.64f),1.061f+t,.217f),
                                V(-.44f+s*(.188f-t*.12f),1.15f+t,.145f-t*.5f),.026f,.003f,hem,white,5);
                        }
                    }
                    else
                    {
                        bone=4;
                        for(int i=0;i<4;i++)
                        {
                            float z=.197f+i*.078f;
                            Pin(V(-.33f+s*.142f,.573f,z),V(-.33f+s*.146f,.688f,z),.019f,.019f,umber,gleam,5);
                        }
                    }
                    bone=1;
                }
            }

            // Wheels share a single axle and one renderer. The pivot sits
            // exactly one radius above the lane, independent of body pitch.
            private void Axle()
            {
                Pin(V(-.411f,0,0),V(.411f,0,0),.041f,.041f,iron,iron);
                for(int s=-1;s<=1;s+=2)
                {
                    float x=s*.357f;
                    Sweep(Vector3.right,Vector3.up,16,
                        R(x-.055f,0,0,.196f,.196f,umber),R(x-.034f,0,0,.222f,.222f,gold),
                        R(x+.034f,0,0,.222f,.222f,iron),R(x+.055f,0,0,.196f,.196f,ink));
                    for(int k=0;k<8;k++)
                    {
                        float a=k*Mathf.PI/4f;
                        var radial=V(0,Mathf.Cos(a),Mathf.Sin(a));
                        var hub=V(x+s*.062f,0,0);
                        Pin(hub,hub+radial*.187f,.025f,.012f,blueSteel,k%2==0?hem:gleam,5);
                        Jewel(hub+radial*.16f,.016f,.017f,.017f,gold,gleam);
                    }
                    Pin(V(x,0,0),V(x+s*.102f,0,0),.091f,.059f,gold,fire,8);
                }
            }

            private void Standard()
            {
                Pin(V(.094f,.58f,-.193f),V(.094f,1.787f,-.193f),.031f,.019f,umber,gold);
                Jewel(V(.094f,1.82f,-.193f),.058f,.098f,.058f,gleam,white);
                for(int s=-1;s<=1;s+=2)
                {
                    ParadeBlade(V(.094f,1.745f,-.193f),V(.094f+.154f*s,1.922f,-.284f),
                        V(.026f*s,-.032f,.018f),white);
                    ParadeBlade(V(.094f,1.467f,-.21f),V(.094f+.095f*s,1.201f,-.816f),
                        V(.021f*s,.067f,.018f),gleam);
                }
                for(int k=0;k<6;k++)
                {
                    float t=k/5f;
                    var point=V(.094f+.093f*t,1.727f-.07f*t,-.193f-.54f*t);
                    point.x+=Mathf.Sin(t*5f)*.076f;
                    Point(point,gleam);
                    Point(point-Vector3.up*(.08f+.043f*t),k==2||k==3?white:hem);
                    Point(point-Vector3.up*(.294f-.11f*t),k==2?gold:cloth);
                    Point(point-Vector3.up*(.32f-.11f*t),gold);
                    if(k==0)continue;
                    for(int j=0;j<3;j++)
                    {
                        int n=pos.Count-4+j;
                        Face(n-4,n-3,n);Face(n,n-3,n+1);
                    }
                }
            }
            private void Diadem()
            {
                var shade=C(0x24414b,.45f);var jade=C(0x70ffe9,.95f);
                for(int s=-1;s<=1;s+=2)
                {
                    for(int i=0;i<4;i++)
                    {
                        float t=i*.18f;
                        var p=V(s*(.22f+.34f*t),.23f-t*.43f,.27f-.45f*t);
                        var tip=V(s*(.53f+.52f*t),.77f-.45f*t,-.16f-.6f*t);
                        var ridge=Vector3.Lerp(p,tip,.45f)+Vector3.up*.11f;
                        Pin(p,ridge,.124f,.094f,shade,gold,6);
                        Pin(ridge,tip,.096f,.007f,i%2==0?gold:blueSteel,jade,6);
                        Jewel(ridge+V(0,.01f,.077f),.047f,.082f,.045f,ink,jade);
                    }
                    Pin(V(0,.22f,.412f),V(.438f*s,.355f,.088f),.061f,.083f,gleam,umber,7);
                    for(int j=0;j<3;j++)
                    {
                        var root=V(s*.157f,.307f,.346f-j*.082f);
                        var tip=V(s*(.139f+.13f*j),1.007f-j*.047f,.155f-.176f*j);
                        ParadeBlade(root,tip,V(.11f*s,.011f,.027f),jade);
                        Jewel(Vector3.Lerp(root,tip,.31f),.077f,.131f,.062f,shade,jade);
                    }
                    Jewel(V(.137f*s,.135f,.403f),.067f,.031f,.042f,gold,jade);
                }
                Jewel(V(0,.313f,.443f),.114f,.198f,.083f,shade,jade);
            }

            public Mesh Prop(string name,int type)
            {
                if(type==0)Axle();else if(type==1)Standard();else Diadem();
                if(indices.Count>5400 || pos.Count==0)throw new BuildFailedException("Invalid ornaments "+name);
                var mesh=new Mesh{name=name};
                mesh.SetVertices(pos);mesh.SetTriangles(indices,0);mesh.SetColors(dye);
                mesh.RecalculateNormals();mesh.RecalculateBounds();
                string path=Generated+"/"+name+".asset";
                AssetDatabase.CreateAsset(mesh,path);
                return Require<Mesh>(path);
            }
        }

        private static void BuildProcession(SkirmishView view)
        {
            view.waveProps=new Mesh[4];
            view.waveDye=JadeMaterial("Vanguard");
            for(int team=0;team<2;team++)
            for(int type=0;type<2;type++)
                view.waveProps[team*2+type]=new VanguardForge(team,0).Prop("Convoy-"+team+"-"+type,type);
            foreach(var joint in view.guardianModel.GetComponentsInChildren<Transform>(true))
            {
                if(joint.name!="Head")continue;
                var crown=new GameObject("Guardian diadem");
                crown.transform.SetParent(joint,false);
                crown.AddComponent<MeshFilter>().sharedMesh=new VanguardForge(0,0).Prop("GuardianDiadem",2);
                var renderer=crown.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=view.waveDye;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                return;
            }
            throw new BuildFailedException("Missing guardian head.");
        }
    }
}
