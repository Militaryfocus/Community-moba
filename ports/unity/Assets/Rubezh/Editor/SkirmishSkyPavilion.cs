using Rubezh.Preview;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // One opaque mesh behind the actor. Vertex alpha selects rigid metal (1),
        // jewels (.85), sparks (.74) or the cloth weight (0 to .6).
        private static void BuildPavilion(GameObject root, SkirmishView view)
        {
            var material=CourtMaterial("Pavilion",Require<Shader>("Assets/Rubezh/Preview/SkyPavilion.shader"));
            var mesh=new LandscapeMesh();
            Color slate=new Color(.065f,.115f,.19f), jade=new Color(.16f,.31f,.37f);
            Color ochre=new Color(.43f,.23f,.09f), gold=new Color(1f,.79f,.43f);
            Color crystal=new Color(.68f,.89f,1f,.85f), edge=new Color(.27f,.61f,.93f,.85f);
            // Faceted lanterns, posts, spires and caps retain a directional highlight.
            void Turn(Vector3 pivot, float y, float top, float r, float end, Color bottom, Color cap)
            {
                const int n=10;
                for(int i=0;i<n;i++)
                {
                    float a=2*Mathf.PI*i/n, b=2*Mathf.PI*(i+1)/n;
                    float light=.76f-.23f*Mathf.Sin(a+.92f);
                    Color Lit(Color ink)=>new Color(ink.r*light,ink.g*light,ink.b*light,ink.a);
                    mesh.Quad(Polar(pivot,r,a,y),Polar(pivot,r,b,y),
                        Polar(pivot,end,b,top),Polar(pivot,end,a,top),Lit(bottom),Lit(cap));
                }
            }

            // Arc of a balcony, with open ogives between the uprights.
            Vector3 Rail(float x,float y) => new Vector3(x,y,2.78f-.078f*x*x);
            for(int i=-6;i<=6;i++)
            {
                float x=.64f*i;
                var origin=Rail(x,0);
                Turn(origin,-1.34f,.09f,.068f,.047f,slate,jade);
                Turn(origin,.09f,.185f,.048f,.104f,ochre,gold);
                Turn(origin,.185f,.32f,.104f,.058f,ochre,gold);
                Turn(origin,.32f,.466f,.061f,.004f,jade,gold);
                if (i==6) continue;
                mesh.Quad(Rail(x,.15f),Rail(x+.64f,.15f),Rail(x+.64f,.225f),Rail(x,.225f),slate,jade);
                mesh.Quad(Rail(x,.225f),Rail(x+.64f,.225f),Rail(x+.64f,.254f),Rail(x,.254f),ochre,gold);
                for(int j=0;j<12;j++)
                {
                    Vector3 Arch(int step,float extra)
                    {
                        float a=step*Mathf.PI/12;
                        return Rail(x+.32f+.32f*Mathf.Cos(a),-.43f+.41f*Mathf.Sin(a)+extra);
                    }
                    mesh.Quad(Arch(j,0),Arch(j+1,0),Arch(j+1,.038f),Arch(j,.038f),slate,ochre);
                }
            }
            for(int side=-1;side<=1;side+=2)
            {
                var pillar=new Vector3(2.65f*side,0,1.56f);
                Turn(pillar,-1.8f,.14f,.38f,.27f,slate,jade);
                Turn(pillar,.14f,.24f,.27f,.36f,ochre,gold);
                Turn(pillar,.24f,.65f,.36f,.24f,jade,slate);
                Turn(pillar,.65f,.71f,.242f,.201f,gold,ochre);
                Turn(pillar,.71f,2.78f,.201f,.12f,slate,jade);
                Turn(pillar,2.78f,2.99f,.13f,.26f,ochre,gold);
                Turn(pillar,2.99f,3.10f,.26f,.173f,slate,ochre);
                Turn(pillar,3.10f,3.35f,.17f,.08f,gold,ochre);
                Turn(pillar,3.35f,4.23f,.08f,.005f,ochre,gold);

                // Suspended cage with a separate cut gem and two gilt prongs.
                var lamp=pillar+new Vector3(-.69f*side,0,.33f);
                Turn(lamp,-1.3f,.33f,.175f,.1f,slate,jade);
                Turn(lamp,.33f,.44f,.097f,.185f,ochre,gold);
                Turn(lamp,.44f,.55f,.18f,.06f,slate,ochre);
                Turn(lamp,.63f,.85f,.004f,.084f,edge,crystal);
                Turn(lamp,.85f,.97f,.084f,.004f,crystal,edge);
                for(int arm=-1;arm<=1;arm+=2)
                {
                    Vector3 Point(int i,float d)=>lamp+new Vector3(arm*(.055f+.108f*Mathf.Sin(i*.36f)+d),
                        .5f+i*.067f,.02f);
                    for(int i=0;i<8;i++)
                        mesh.Quad(Point(i,0),Point(i+1,0),Point(i+1,.025f),Point(i,.025f),ochre,gold);
                }

                // The seams, folds and lozenge are woven into the same ribbon,
                // using shared positions to avoid translucent sorting artifacts.
                Vector3 Silk(float u,float v)=>pillar+new Vector3(side*(u-.5f)*.7f,
                    2.92f-v*(2.45f-.42f*(1-Mathf.Abs(2*u-1))),-.28f-.20f*v+.036f*Mathf.Sin(16*u+1.6f*v));
                Color Thread(float u,float v)
                {
                    // Red is the fold light. Interpolate the embroidery coordinates
                    // across each triangle instead of painting a grid of pixels.
                    float light=.72f+.19f*Mathf.Sin(16*u+v)+.09f*Mathf.Sin(v*12);
                    return new Color(light,u,v,.6f*v);
                }
                for(int j=0;j<36;j++)
                for(int i=0;i<16;i++)
                {
                    float l=i/16f,r=(i+1)/16f,a=j/36f,b=(j+1)/36f;
                    var tl=Silk(l,a); var tr=Silk(r,a); var bl=Silk(l,b); var br=Silk(r,b);
                    mesh.Triangle(tl,tr,br,Thread(l,a),Thread(r,a),Thread(r,b));
                    mesh.Triangle(tl,br,bl,Thread(l,a),Thread(r,b),Thread(l,b));
                }
            }
            // The astrolabe and two suspended chimes share the balcony draw.
            // A reserved alpha interval is the rotating brass wheel.
            Color wheel=new Color(.74f,.46f,.19f,.963f),brass=new Color(1f,.86f,.47f,.963f);
            Color glass=new Color(.49f,.95f,1f,.963f);
            Vector3 Meridian(float angle,float r,float dz)=>new Vector3(
                r*Mathf.Cos(angle),1.53f+r*Mathf.Sin(angle),2.72f+dz);
            for(int j=0;j<96;j++)
            {
                float a=j*Mathf.PI/48,b=(j+1)*Mathf.PI/48;
                mesh.Quad(Meridian(a,1.323f,.02f),Meridian(b,1.323f,.02f),
                    Meridian(b,1.352f,-.027f),Meridian(a,1.352f,-.027f),ochre,gold);
                mesh.Quad(Meridian(a,1.352f,-.027f),Meridian(b,1.352f,-.027f),
                    Meridian(b,1.391f,.024f),Meridian(a,1.391f,.024f),gold,jade);
                mesh.Quad(Meridian(a,1.226f,-.02f),Meridian(b,1.226f,-.02f),
                    Meridian(b,1.24f,-.044f),Meridian(a,1.24f,-.044f),wheel,brass);
                if(j%2!=0)continue;
                var left=Meridian(a-.027f,1.234f,-.044f);
                var right=Meridian(a+.027f,1.234f,-.044f);
                var tip=Meridian(a,j%8==0?.992f:1.168f,-.061f);
                var ridge=Meridian(a,1.208f,-.10f);
                mesh.Triangle(left,ridge,tip,wheel,brass,brass);
                mesh.Triangle(ridge,right,tip,glass,wheel,wheel);
                if(j%8==0)
                {
                    var peak=Meridian(a,1.477f,-.041f);
                    mesh.Triangle(left,peak,ridge,wheel,brass,glass);
                    mesh.Triangle(right,ridge,peak,brass,wheel,brass);
                }
            }
            for(int side=-1;side<=1;side+=2)
            {
                // Three gilt chains, each carrying a different length of glass.
                for(int i=0;i<3;i++)
                {
                    var pivot=new Vector3(side*(1.74f+.22f*i),0,1.97f-.21f*i);
                    float baseY=2.15f-.17f*i+.08f*side;
                    Turn(pivot,baseY,3.54f,.006f,.006f,ochre,gold);
                    Turn(pivot,baseY-.07f,baseY,.098f,.016f,gold,ochre);
                    Turn(pivot,baseY-.23f,baseY-.07f,.05f,.072f,edge,crystal);
                    Turn(pivot,baseY-.28f,baseY-.23f,.071f,.054f,ochre,gold);
                    Turn(pivot,baseY-.44f,baseY-.28f,.002f,.031f,edge,gold);
                }
            }
            var random=new System.Random(2963);
            for(int i=0;i<68;i++)
            {
                float x=(.66f+Unit(random)*2.5f)*(i%2==0?1:-1);
                var p=new Vector3(x,.23f+3.4f*Unit(random),.85f+.46f*Unit(random));
                float size=.006f+Unit(random)*.012f;
                Color mote=new Color(1,.79f,.47f,.74f);
                Vector3 dx=Vector3.right*size,dy=Vector3.up*(1.9f*size);
                mesh.Quad(p-dx,p+dy,p+dx,p-dy,mote,mote);
            }
            PersistLandscapeCell(root,"Pavilion",mesh,material,false);
            view.pavilion=root.transform.Find("Pavilion").GetComponent<Renderer>();
            view.pavilion.receiveShadows=false;
        }
    }
}
