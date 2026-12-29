using System;
using System.Collections.Generic;
using V = System.Numerics.Vector3;

namespace Rubezh.EditorTools
{
    // Geometry in the imported Knight_Runtime_Rig bind space (+Z forward).
    // All joints are resolved by name by the importer. Each articulated
    // plate is rigid and overlaps its neighbour at the hinge.
    internal sealed class GranitForge
    {
        internal readonly List<V> Positions = new List<V>();
        internal readonly List<uint> Paint = new List<uint>();
        internal readonly List<string> Joints = new List<string>();
        internal readonly List<int> Triangles = new List<int>();
        private string joint = "Hips";
        private readonly int lod, round, bevel;
        private static readonly V X=V.UnitX, Y=V.UnitY, Z=V.UnitZ;
        // The last channel selects fabric, enamel, metal or light in Vanguard.
        private const uint Night=0x10183318, Cloth=0x24265312, Silk=0x63389a15, Plum=0xa464bd18;
        private const uint Edge=0x24284964, Iron=0x37477488, Steel=0x617da398, Frost=0xaecde5a8;
        private const uint Shell=0xe6f3f5a8, Shade=0x70412b67, Brass=0xba6b3296, Gold=0xf5b647a0;
        private const uint Sun=0xffe6a691, Reef=0x08445760, Jade=0x12868d77, Wave=0x34ccbe91;
        private const uint Light=0x54f8edff, Ice=0xceffffff;

        private static V P(float x,float y,float z) => new V(x,y,z);
        private void Face(int a,int b,int c)
        {
            Triangles.Add(a); Triangles.Add(b); Triangles.Add(c);
        }
        private static float Arc(float t,float exponent) =>
            Math.Sign(t)*(float)Math.Pow(Math.Abs(t),exponent);

        private void Loft(int n,V axis,V across,float exponent,params (V at,float w,float h,uint color)[] rows)
        {
            var v=V.Normalize(V.Cross(axis,across));
            var u=V.Normalize(V.Cross(v,axis));
            int first=Positions.Count;
            for(int j=0;j<rows.Length;j++)
            {
                var q=rows[j];
                for(int i=0;i<n;i++)
                {
                    double a=(i+.5)*Math.PI*2/n;
                    float c=Arc((float)Math.Cos(a),exponent), s=Arc((float)Math.Sin(a),exponent);
                    Positions.Add(q.at+u*(q.w*c)+v*(q.h*s));
                    Paint.Add(q.color); Joints.Add(joint);
                    if(j==0)continue;
                    int l=first+j*n+i,r=first+j*n+(i+1)%n;
                    Face(l-n,r-n,r); Face(l-n,r,l);
                }
            }
            // Separate cap normals from the sides. A shared vertex on a
            // triangulated cap would pull the lighting towards its fan root.
            int last=Positions.Count-n;
            for(int i=0;i<2*n;i++)
            {
                int k=i<n?first+i:last+i-n;
                Positions.Add(Positions[k]); Paint.Add(Paint[k]); Joints.Add(joint);
            }
            first=Positions.Count-2*n;
            last=first+n;
            for(int i=1;i<n-1;i++)
            {
                Face(first,first+i+1,first+i);
                Face(last,last+i,last+i+1);
            }
        }

        // Chamfered armour, aligned along its long axis. The low level
        // keeps the same endpoints but omits the intermediate chamfer.
        private void Plate(V a,V b,float w,float h,uint color,uint rim,float end=1f,int n=0)
        {
            V d=b-a, u=Math.Abs(d.X)>.82f*d.Length()?Z:X;
            if(n==0)n=bevel;
            if(lod>=2)
                Loft(n,d,u,.56f,(a,w,h,color),(b,w*end,h*end,rim));
            else
                Loft(n,d,u,.56f,(a,w*.82f,h*.82f,Edge),(a+d*.12f,w,h,color),
                    (b-d*.15f,w*end,h*end,color),(b,w*end*.84f,h*end*.84f,rim));
        }

        private void Gem(V at,V normal,V up,float size)
        {
            var side=V.Normalize(V.Cross(up,normal));
            V N=V.Normalize(normal)*size;
            Loft(4,normal,up+side,1,(at-N*.08f,size,size,Brass),(at+N*.16f,size,size,Sun),
                (at+N*.195f,.73f*size,.73f*size,Reef),(at+N*.34f,.60f*size,.60f*size,Wave),
                (at+N*.58f,.12f*size,.12f*size,Ice));
        }

        private void Body()
        {
            joint="Hips";
            Plate(P(0,.788f,0),P(0,1.04f,0),.253f,.186f,Night,Cloth);
            // Split tabard, with a bright woven border front and back.
            foreach(int s in new[]{-1,1})
            {
                Loft(6,Y,X,.48f,(P(0,.553f,.254f*s),.052f,.016f,Gold),
                    (P(0,.623f,.244f*s),.127f,.023f,Gold),(P(0,.644f,.242f*s),.124f,.023f,Silk),
                    (P(0,.907f,.183f*s),.109f,.024f,Cloth));
                if(lod<2)
                    for(int t=-1;t<=1;t+=2)
                        Plate(P(0,.675f,.27f*s),P(t*.113f,.777f,.233f*s),.011f,.009f,Sun,Gold,.52f,4);
            }
            joint="Spine";
            Loft(round,Y,X,.85f,(P(0,.920f,0),.259f,.187f,Shade),(P(0,.944f,0),.261f,.191f,Gold),
                (P(0,1.001f,0),.258f,.191f,Iron),(P(0,1.025f,0),.252f,.192f,Sun));
            Gem(P(0,.979f,.196f),Z,Y,.083f);
            joint="Spine1";
            Plate(P(0,1.007f,0),P(0,1.28f,-.015f),.225f,.173f,Iron,Jade,1.26f,round);
            if(lod<3)
                for(int i=0;i<3;i++)
                    Plate(P(0,1.026f+i*.052f,.021f),P(0,1.088f+i*.052f,.015f),
                        .232f+i*.012f,.177f+i*.008f,Reef,i==0?Gold:Wave,1.03f,round);
            joint="Chest";
            Loft(round,Y,X,.79f,(P(0,1.12f,0),.23f,.192f,Reef),(P(0,1.17f,-.008f),.289f,.21f,Brass),
                (P(0,1.19f,-.01f),.3f,.215f,Sun),(P(0,1.33f,-.012f),.354f,.234f,Jade),
                (P(0,1.407f,-.036f),.31f,.193f,Wave),(P(0,1.45f,-.035f),.198f,.171f,Edge));
            foreach(int s in new[]{-1,1})
            {
                // Inlaid golden ribs around the central stone.
                for(int i=0;i<(lod<2?3:1);i++)
                {
                    float y=1.177f+.064f*i;
                    Plate(P(.018f*s,y,.21f),P(.248f*s,y+.103f,.137f),.042f,.037f,
                        i==0?Gold:Steel,i==0?Sun:Shell,.78f);
                }
                Plate(P(.064f*s,1.363f,-.236f),P(.241f*s,1.48f,-.157f),.05f,.045f,Gold,Sun,.82f);
            }
            Gem(P(0,1.294f,.224f),Z,Y,.136f);
            // Turbine on the back reads in the overhead follow camera.
            V hub=P(0,1.303f,-.245f),normal=V.Normalize(Y*.38f-Z);
            Loft(round,normal,X,1,(hub-normal*.074f,.168f,.168f,Edge),(hub,.18f,.18f,Brass),
                (hub+normal*.037f,.169f,.169f,Gold),(hub+normal*.045f,.143f,.143f,Sun),
                (hub+normal*.05f,.133f,.133f,Reef),(hub+normal*.048f,.094f,.094f,Light));
            Gem(hub+normal*.044f,normal,Y,.122f);
            // The fan is tipped up towards the tactical camera. The open
            // wedges preserve the darker gaps between its porcelain blades.
            if(lod<3)
            {
                var tangent=V.Normalize(V.Cross(X,normal));
                int blades=lod==0?12:8;
                for(int i=0;i<blades;i++)
                {
                    double a=i*(Math.PI*2/blades);
                    V r=X*(float)Math.Cos(a)+tangent*(float)Math.Sin(a);
                    V side=V.Cross(r,normal);
                    var center=hub+normal*.059f;
                    Loft(lod==0?8:4,r,side,.61f,
                        (center+r*.064f,.013f,.009f,Reef),
                        (center+r*.093f+side*.014f,.025f,.019f,Jade),
                        (center+r*.123f+side*.044f,.017f,.012f,Shell));
                }
            }
            joint="Neck";
            Plate(P(0,1.353f,-.02f),P(0,1.563f,-.016f),.134f,.119f,Cloth,Silk,.91f,round);
        }

        private void Helm()
        {
            joint="Head";
            Loft(round,Y,X,.79f,(P(0,1.42f,.017f),.109f,.099f,Brass),
                (P(0,1.485f,.01f),.152f,.149f,Edge),(P(0,1.59f,.007f),.155f,.156f,Night),
                (P(0,1.622f,-.006f),.161f,.169f,Gold),(P(0,1.653f,-.017f),.164f,.171f,Sun),
                (P(0,1.724f,-.025f),.134f,.143f,Steel),(P(0,1.769f,-.03f),.084f,.089f,Frost));
            // Visor and swept cheek guards leave a narrow uninterrupted eye slit.
            foreach(int s in new[]{-1,1})
            {
                Plate(P(.008f*s,1.553f,.167f),P(.119f*s,1.587f,.112f),.016f,.018f,Ice,Light,.74f,4);
                Plate(P(.061f*s,1.436f,.145f),P(.147f*s,1.567f,.08f),.042f,.051f,Gold,Sun,.9f);
                Loft(bevel,Y,X,.72f,(P(.128f*s,1.53f,-.001f),.043f,.07f,Brass),
                    (P(.172f*s,1.63f,-.037f),.057f,.069f,Gold),
                    (P(.194f*s,1.712f,-.112f),.041f,.058f,Sun),
                    (P(.210f*s,1.806f,-.17f),.006f,.009f,Shell));
                if(lod<2)
                {
                    Gem(P(.168f*s,1.591f,.022f),X*s,Y,.06f);
                    for(int i=-1;i<=1;i++)
                        Plate(P((.032f+.018f*i)*s,1.477f,.161f),P((.036f+.021f*i)*s,1.524f,.169f),
                            .006f,.01f,Iron,Frost,1,4);
                }
            }
            Plate(P(0,1.464f,.137f),P(0,1.536f,.139f),.063f,.031f,Steel,Iron,1.28f);
            Plate(P(0,1.511f,.166f),P(0,1.65f,.17f),.013f,.02f,Gold,Sun,1.7f);
            // Ridged crest sweeping back like a breaking wave.
            Loft(bevel,Y,X,.66f,(P(0,1.617f,.047f),.058f,.138f,Gold),(P(0,1.748f,.011f),.049f,.173f,Sun),
                (P(0,1.802f,-.05f),.038f,.151f,Jade),(P(0,1.861f,-.143f),.007f,.081f,Light));
            Gem(P(0,1.669f,.169f),Z,Y,.06f);
            // Counter-swept ridges over the eyes and temple vents.
            foreach(int s in new[]{-1,1})
            {
                Plate(P(.018f*s,1.579f,.171f),P(.148f*s,1.643f,.093f),
                    .021f,.017f,Reef,Wave,.88f,lod==0?8:4);
                Loft(lod==0?10:4,Y,X,.66f,
                    (P(.032f*s,1.669f,.107f),.042f,.066f,Gold),
                    (P(.081f*s,1.742f,.057f),.033f,.095f,Reef),
                    (P(.106f*s,1.786f,-.044f),.027f,.069f,Wave),
                    (P(.114f*s,1.821f,-.162f),.008f,.013f,Frost));
                if(lod<2)
                    for(int i=0;i<3;i++)
                        Plate(P(.082f*s,1.463f+.021f*i,.141f),
                            P(.143f*s,1.509f+.018f*i,.092f),.008f,.009f,Edge,Steel,.84f,4);
            }
        }

        private void Leg(int s,string side)
        {
            joint="Thigh"+side;
            V knee=P(.158f*s,.514f,.006f);
            Plate(knee-Y*.04f,P(.14f*s,.919f,0),.11f,.115f,Cloth,Silk,1.21f,round);
            // Lamellar skirt. The lower plates follow the legs during a stride.
            int layers=lod<3?3:1;
            for(int i=0;i<layers;i++)
            {
                V q=P((.219f-.017f*i)*s,.649f+.094f*i,-.028f);
                Loft(bevel,Y,X,.56f,(q,.121f,.188f,Gold),(q+Y*.032f,.124f,.185f,Sun),
                    (q+Y*.098f,.11f,.158f,i==0?Iron:Jade),
                    (q+Y*.156f-X*s*.022f,.088f,.131f,Reef));
            }
            joint="Shin"+side;
            V ankle=P(.19f*s,.109f,-.049f);
            Loft(round,Y,X,.66f,(ankle,.11f,.12f,Brass),(ankle+Y*.073f,.115f,.135f,Gold),
                (knee-Y*.14f,.127f,.128f,Iron),(knee-Y*.083f,.137f,.14f,Steel),
                (knee-Y*.066f,.138f,.142f,Sun),(knee,.099f,.096f,Night));
            Plate(knee-Y*.13f+Z*.113f,knee+Y*.094f+Z*.083f,.08f,.062f,Steel,Frost,1.37f);
            if(lod<3)
                for(int t=-1;t<=1;t+=2)
                    Plate(knee+Z*.171f-Y*.063f,knee+P(t*.082f,.049f,.142f),.018f,.02f,Gold,Sun,.79f,4);
            if(lod<2)
                Plate(ankle+Y*.046f+Z*.131f,knee-Y*.112f+Z*.137f,.014f,.019f,Gold,Sun,1.8f);
            joint="Foot"+side;
            Loft(bevel,Y,X,.44f,(P(.206f*s,.008f,.041f),.13f,.209f,Night),
                (P(.206f*s,.055f,.041f),.133f,.209f,Brass),(P(.212f*s,.107f,.06f),.128f,.185f,Gold),
                (P(.189f*s,.173f,-.033f),.119f,.129f,Steel));
            if(lod<3)
                for(int i=0;i<2;i++)
                    Plate(P(.213f*s,.098f,.169f-.071f*i),P(.213f*s,.148f+.023f*i,.156f-.086f*i),
                        .113f,.055f,Iron,Frost,.84f);
        }

        private void Arm(int s,string side)
        {
            V upper=P(s*.279f,1.35f,-.039f), elbow=P(.348f*s,1.127f,-.045f);
            V wrist=P(.476f*s,.958f,.061f), palm=P(s*.47f,.868f,.099f);
            joint="UpperArm"+side;
            Plate(elbow-Y*.064f,upper+Y*.044f,.122f,.118f,Iron,Reef,1.36f,round);
            if(lod<3) Plate(elbow+Y*.031f,elbow+Y*.11f,.146f,.136f,Gold,Steel,1.03f,round);
            // Vaulted pauldrons capped with porcelain and a flared gilded lip.
            V q=upper+X*(.116f*s);
            Loft(round,Y,X,.71f,(q-Y*.116f,.186f,.177f,Edge),(q-Y*.064f,.232f,.219f,Reef),
                (q-Y*.026f,.239f,.24f,Gold),(q+Y*.017f,.229f,.237f,Sun),
                (q+Y*.12f,.189f,.191f,Jade),(q+Y*.157f,.164f,.17f,Wave),
                (q+Y*.19f,.129f,.123f,Frost),(q+Y*.205f,.085f,.087f,Shell));
            Gem(q+Y*.2f,Y,s*X,.103f);
            // Scalloped plates wrap both sides, including the back view.
            // Keep the large outer vanes in every tier of the model.
            foreach(int f in new[]{-1,1})
            {
                var root=q+P(.074f*s,.09f,.116f*f);
                Loft(lod==0?12:4,Y,X,.71f,
                    (root,.106f,.077f,Reef),
                    (root+P(.032f*s,.091f,.016f*f),.094f,.063f,Gold),
                    (root+P(.046f*s,.115f,0),.081f,.046f,Sun),
                    (root+P(.069f*s,.169f,-.068f),.056f,.048f,Jade),
                    (root+P(.106f*s,.233f,-.188f),.009f,.009f,Shell));
                if(lod<3)
                {
                    for(int j=0;j<3;j++)
                    {
                        var p=q+P(.064f*s,.09f,.12f*f);
                        var end=p+P((.14f+j*.018f)*s,-.11f+j*.051f,.031f*f);
                        Plate(p+P(0,-.015f*j,.071f*f),end,
                            .023f,.019f,j==0?Steel:Gold,j==0?Frost:Sun,.47f,lod==0?8:4);
                    }
                    if(lod==0)
                        for(int j=-2;j<=2;j++)
                        {
                            var at=q+P(j*.072f,.002f,(.236f-j*j*.012f)*f);
                            Plate(at-Z*(.014f*f),at+Z*(.017f*f),.017f,.017f,Brass,Sun,.82f,8);
                        }
                }
            }
            // Counterweight over the hammer shoulder, sweeping behind the
            // silhouette. The single asymmetrical wing persists at a distance.
            if(s<0)
            {
                for(int row=0;row<(lod<2?3:2);row++)
                {
                    V root=q+P(-.12f,.044f,.054f-row*.083f);
                    Loft(lod<2?8:4,Y,X,.66f,(root,.099f,.074f,Reef),
                        (root+P(-.061f,.103f,-.076f),.103f,.072f,Gold),
                        (root+P(-.113f,.179f,-.118f),.072f,.051f,row==0?Wave:Jade),
                        (root+P(-.203f,.329f-row*.039f,-.231f),.009f,.011f,Shell));
                }
            }
            if(lod<3)
            {
                Gem(q+Z*.214f+Y*.034f,Z,Y,.105f);
                Plate(q+P(.121f*s,.018f,-.21f),q+P(-.073f*s,.102f,-.204f),.018f,.031f,Gold,Sun,.67f);
                for(int i=-1;i<=1;i++)
                {
                    V root=q+P(.124f*s,.031f,.123f*i);
                    Loft(bevel,Y,X,.67f,(root,.071f,.062f,Brass),
                        (root+P(.045f*s,.066f,-.023f),.064f,.058f,Gold),
                        (root+P(.088f*s,.109f,-.047f),.043f,.043f,i==0?Frost:Sun),
                        (root+P((i==0?.147f:.114f)*s,i==0?.201f:.147f,-.092f),.007f,.009f,Shell));
                }
            }
            if(lod<2)
                for(int i=0;i<12;i++)
                {
                    double a=i*Math.PI/6;
                    V outwards=P((float)Math.Sin(a),0,(float)Math.Cos(a));
                    V bolt=q+outwards*.229f;
                    Plate(bolt-outwards*.029f,bolt+outwards*.025f,.016f,.016f,Brass,Sun,.82f);
                }

            joint="Forearm"+side;
            Plate(wrist-Y*.04f,elbow+Y*.037f,.109f,.106f,Steel,Iron,1.16f,round);
            V d=V.Normalize(elbow-wrist);
            Plate(wrist-d*.052f,wrist+d*.034f,.133f,.137f,Brass,Sun,1.03f,round);
            if(lod<3)
            {
                Plate(wrist+d*.05f,elbow-d*.032f,.138f,.132f,Reef,Wave,1.09f,round);
                Plate(elbow-d*.064f,elbow-d*.013f,.154f,.145f,Gold,Sun,1.02f,round);
                Gem((wrist+elbow)*.5f+Z*.131f,Z,Y,.081f);
            }
            joint="Hand"+side;
            Plate(palm-Y*.088f,wrist+Y*.021f,.112f,.116f,Iron,Steel,.84f,round);
            if(lod<3)
            {
                for(int i=0;i<4;i++)
                {
                    V f=palm+P(s*.067f,.062f-.039f*i,.036f);
                    Plate(f-Z*.061f,f+Z*.079f,.038f,.021f,Steel,i==0?Sun:Frost,.84f);
                }
                Plate(palm+P(-.066f*s,.049f,.052f),palm+P(-.051f*s,-.024f,.11f),.044f,.039f,Steel,Gold);
            }
        }

        private void Hammer()
        {
            joint="Hand.L";
            V grip=P(-.47f,.868f,.099f), shaft=V.Normalize(P(.07f,.315f,.946f));
            V head=grip+.438f*shaft;
            Plate(grip-shaft*.359f,head,.039f,.039f,Shade,Gold,1,round);
            Plate(grip-shaft*.386f,grip-shaft*.288f,.048f,.048f,Gold,Sun,1.36f);
            if(lod<2)
                for(int i=-3;i<=3;i++)
                    Plate(grip+shaft*(.073f*i-.021f),grip+shaft*(.073f*i+.005f),.045f,.045f,Brass,Sun);
            Loft(bevel,X,shaft,.47f,(head-X*.255f,.141f,.144f,Edge),(head-X*.17f,.172f,.171f,Gold),
                (head,.152f,.149f,Jade),(head+X*.17f,.172f,.171f,Gold),(head+X*.255f,.141f,.144f,Edge));
            foreach(int s in new[]{-1,1})
            {
                var outwards=X*s;
                Loft(bevel,outwards,shaft,.47f,(head+outwards*.153f,.175f,.181f,Brass),
                    (head+outwards*.184f,.182f,.189f,Sun),(head+outwards*.233f,.182f,.189f,Steel),
                    (head+outwards*.269f,.158f,.166f,Shell));
                if(lod<3)
                {
                    Gem(head+outwards*.269f,outwards,shaft,.151f);
                    Plate(head+outwards*.099f,head+outwards*.132f,.18f,.175f,Reef,Wave);
                }
            }
            // The broad face shows a dark notch and two luminous strike
            // rails so it cannot be confused with the infantry shield.
            foreach(int s in new[]{-1,1})
            {
                var a=head+shaft*.138f+X*(s*.081f);
                var b=head+shaft*.186f+X*(s*.159f);
                Plate(a,b,.032f,.037f,Brass,Sun,.86f,6);
                if(lod<3)Plate(a+shaft*.024f,b+shaft*.024f,.014f,.016f,Jade,Light,.65f,6);
            }
            Gem(head+shaft*.151f,shaft,X,.151f);
            if(lod<2)Gem(head+P(0,.141f,-.047f),P(0,.946f,-.315f),X,.114f);
            // Oversized steel teeth and jade channels on the hammer faces.
            var up=V.Normalize(V.Cross(shaft,X));
            foreach(int s in new[]{-1,1})
            {
                var cap=head+X*(s*.249f);
                int teeth=lod<2?8:4;
                for(int j=0;j<teeth;j++)
                {
                    double a=j*(Math.PI*2/teeth);
                    var rad=up*(float)Math.Cos(a)+shaft*(float)Math.Sin(a);
                    var tooth=cap+rad*.144f;
                    Plate(tooth-X*(.037f*s),tooth+X*(.071f*s),
                        .049f,.042f,Steel,Frost,.67f,lod==0?8:4);
                    if(lod<2)
                        Plate(tooth+X*(.063f*s),tooth+X*(.079f*s),
                            .024f,.024f,Jade,Wave,.81f,4);
                }
                if(lod<3)
                {
                    var q=head+X*(.194f*s);
                    for(int i=-1;i<=1;i++)
                        Plate(q+up*.174f+shaft*(i*.076f),q+up*.215f+shaft*(i*.076f-.017f),
                            .027f,.026f,Brass,Gold,.64f,lod==0?8:4);
                }
            }
        }

        private void Link(V at,V down,V across)
        {
            V normal=V.Cross(down,across);
            int steps=lod==0?14:10;
            int first=Positions.Count;
            for(int i=0;i<steps;i++)
            {
                double f=i*(Math.PI*2/steps);
                float c=(float)Math.Cos(f), s=(float)Math.Sin(f);
                V center=at+down*(.065f*c)+across*(.041f*s);
                V radial=V.Normalize(down*(.041f*c)+across*(.065f*s));
                Positions.Add(center+radial*.018f);Paint.Add(Steel);
                Positions.Add(center+normal*.018f);Paint.Add(Sun);
                Positions.Add(center-radial*.018f);Paint.Add(Edge);
                Positions.Add(center-normal*.018f);Paint.Add(Brass);
                for(int j=0;j<4;j++)Joints.Add(joint);
            }
            for(int i=0;i<steps;i++)
                for(int j=0;j<4;j++)
                {
                    int a=first+i*4,b=first+(i+1)%steps*4,k=(j+1)%4;
                    Face(a+j,b+j,b+k);Face(a+j,b+k,a+k);
                }
        }

        private void Grapnel()
        {
            joint="Hand.R";
            V grip=P(.47f,.87f,.1f), cap=grip+P(.027f,.067f,.244f);
            Plate(grip-Z*.141f,cap,.048f,.049f,Reef,Gold,1.13f);
            Plate(cap-Z*.078f,cap+Z*.023f,.086f,.095f,Brass,Sun,.87f);
            Gem(cap+Z*.028f,Z,Y,.076f);
            // Compact anchor suspended from the same fist as the cast VFX.
            V heel=cap+P(.078f,-.468f,.031f);
            if(lod<2)
            {
                // Real interleaved links, each attached to the same hand.
                // Alternating face angles keep the holes open to the camera.
                V down=V.Normalize(heel-cap);
                V left=V.Normalize(V.Cross(down,X+Z));
                V side=V.Normalize(V.Cross(down,left));
                for(int i=0;i<5;i++)
                    Link(V.Lerp(cap,heel,.10f+.20f*i),down,i%2==0?left:side);
            }
            else
            {
                Plate(cap,heel,.037f,.04f,Iron,Gold,1.21f);
                for(int i=0;i<5;i++)
                {
                    V link=V.Lerp(cap,heel,.1f+.2f*i);
                    Plate(link-Y*.018f,link+Y*.016f,.051f,.047f,Gold,Sun);
                }
            }
            V axis=V.Normalize(P(1,0,.49f));
            foreach(int s in new[]{-1,1})
            {
                V side=axis*s;
                Loft(bevel,Y,Z,.67f,(heel-Y*.084f,.032f,.044f,Gold),(heel+side*.078f-Y*.037f,.043f,.081f,Steel),
                    (heel+side*.146f+Y*.046f,.036f,.059f,Frost),(heel+side*.155f+Y*.148f,.024f,.046f,Gold),
                    (heel+side*.117f+Y*.197f,.006f,.009f,Sun));
            }
            Gem(heel+Z*.041f,Z,Y,.074f);
        }

        // The same deep-cut sabaton and brow read at every distance. Only
        // close meshes carry the separate knuckle guards, articulation seams
        // and alternating brass and porcelain scales.
        private void Breakwater(int s,string side)
        {
            int n=lod==0?8:4;
            joint="Head";
            Loft(n,X*s,Y,.53f,(P(.021f*s,1.535f,.168f),.009f,.009f,Reef),
                (P(.073f*s,1.542f,.153f),.012f,.016f,Wave),
                (P(.132f*s,1.568f,.092f),.005f,.006f,Gold));
            joint="Foot"+side;
            V toe=P(.207f*s,.059f,.227f);
            Loft(n,Y,X,.55f,(toe-Y*.029f,.113f,.021f,Iron),(toe,.125f,.033f,Steel),
                (toe+Y*.046f,.109f,.023f,Frost),(toe+Y*.061f-Z*.04f,.074f,.021f,Gold));
            if(lod>=3)return;
            joint="Shin"+side;
            V knee=P(.158f*s,.504f,.149f);
            Gem(knee+Z*.019f,Z,Y,.047f);
            for(int j=0;j<3;j++)
            {
                V q=P(.179f*s,.207f+j*.059f,.092f+.013f*j);
                for(int t=-1;t<=1;t+=2)
                    Loft(n,X*t,Y,.54f,(q,.023f,.019f,Steel),
                        (q+P(.067f*t,.023f,-.017f),.024f,.018f,j==2?Gold:Reef),
                        (q+P(.124f*t,.074f,-.069f),.009f,.01f,j==2?Sun:Wave));
            }
            joint="Hand"+side;
            V grip=P(.47f*s,.87f,.1f);
            for(int j=0;j<4;j++)
            {
                var jointAt=grip+P(.083f*s,.06f-j*.039f,.101f);
                Loft(n,Z,X,.68f,(jointAt-Z*.067f,.033f,.021f,Iron),
                    (jointAt,.039f,.019f,j==0?Gold:Steel),
                    (jointAt+P(-.025f*s,-.002f,.027f),.027f,.017f,Frost),
                    (jointAt+P(-.058f*s,-.004f,.023f),.015f,.014f,Reef));
                if(lod==0)Plate(jointAt+X*(.023f*s)-Z*.026f,jointAt+X*(.044f*s)-Z*.026f,
                    .011f,.012f,Brass,Sun,.86f,6);
            }
            if(lod>=2)return;
            joint="Chest";
            // Braced yoke ties the turbine into the cuirass.
            for(int i=0;i<4;i++)
            {
                V q=P(.159f*s,1.199f+i*.064f,-.234f);
                Loft(n,X*s,Y,.59f,(q,.021f,.02f,Gold),(q+P(.069f*s,.031f,.013f),.023f,.021f,Steel),
                    (q+P(.119f*s,.061f,.09f),.015f,.016f,Wave));
            }
            joint="Thigh"+side;
            for(int i=0;i<3;i++)
            {
                V q=P((.219f-.017f*i)*s,.675f+.094f*i,.158f);
                Plate(q-X*.067f+Z*-.018f,q+X*.067f-Z*.018f,.012f,.018f,Brass,Gold,1,n);
                if(lod==0)
                {
                    for(int t=-1;t<=1;t+=2)
                        Plate(q+P(.052f*t,0,-.023f),q+P(.052f*t,0,.006f),.009f,.009f,Brass,Sun,1,6);
                    Gem(q,Z,Y,.027f);
                }
            }
        }

        // A stepped comb on each arm reads above the shoulder from the
        // overhead camera. Match the silhouette at all four distances,
        // keeping the brass sockets and separate inlay on the close LODs.
        private void TideComb(int s,string side)
        {
            joint="UpperArm"+side;
            int n=lod==0?12:lod==1?8:4;
            for(int j=0;j<3;j++)
            {
                V q=P(s*(.408f+.041f*j),1.409f-j*.045f,-.076f);
                V end=P(s*(.661f+j*.059f),1.736f-j*.127f,-.302f-j*.043f);
                V mid=V.Lerp(q,end,.54f)+P(.044f*s,.023f,.067f);
                V dir=end-q;
                Loft(n,dir,Z,.63f,
                    (q,.132f,.061f,Reef),
                    (mid,.097f,.086f,j==1?Gold:Jade),
                    (V.Lerp(mid,end,.68f),.048f,.047f,j==1?Sun:Wave),
                    (end,.009f,.012f,Shell));
                if(lod>=2)continue;
                Loft(n,dir,Z,.6f,
                    (q+Z*.098f,.012f,.026f,Brass),
                    (mid+Z*.093f,.015f,.022f,Gold),
                    (end+Z*.006f,.004f,.007f,Sun));
                if(lod==0)
                {
                    Gem(mid+Z*.102f,Z,Y,.031f);
                    for(int i=1;i<=3;i++)
                    {
                        V p=V.Lerp(mid,end,.16f*i)+Z*(.1f-.015f*i);
                        Plate(p-X*(.024f*s),p+X*(.019f*s)+Y*.009f,.005f,.007f,Brass,Sun,.86f,6);
                    }
                }
            }
            if(lod>1)return;
            joint="Head";
            for(int i=0;i<3;i++)
            {
                var a=P(s*(.036f+.016f*i),1.673f+i*.006f,.142f-.002f*i);
                Loft(n,X*s,Y,.56f,(a,.007f,.009f,Reef),
                    (a+P(s*.067f,.028f+.01f*i,-.023f),.009f,.011f,Gold),
                    (a+P(s*.109f,.062f+.016f*i,-.094f),.003f,.006f,Sun));
            }
        }

        internal GranitForge(int level)
        {
            if(level<0 || level>3)throw new ArgumentOutOfRangeException(nameof(level));
            lod=level;
            round=new[]{28,16,10,6}[lod];
            bevel=new[]{18,10,8,4}[lod];
            Body();
            Helm();
            Leg(-1,".L"); Leg(1,".R");
            Arm(-1,".L"); Arm(1,".R");
            Hammer();
            Grapnel();
            Breakwater(-1,".L"); Breakwater(1,".R");
            TideComb(-1,".L"); TideComb(1,".R");
        }
    }
}
