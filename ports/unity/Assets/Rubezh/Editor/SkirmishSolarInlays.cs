using Rubezh.Preview;
using Rubezh.Simulation;
using UnityEditor.Build;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        // Cut stone and brass, baked into the scene beside the existing paving.
        // No lights, decals, extra textures, animation or new material instances.
        private sealed class SolarMosaic
        {
            private readonly LandscapeMesh mesh;
            private readonly Vector2 origin, along, across;
            private readonly float height;
            private readonly Color brass = new Color(.64f,.46f,.23f);
            private readonly Color ivory = new Color(.75f,.68f,.47f);
            private readonly Color slate = new Color(.20f,.30f,.32f);
            private readonly Color patina = new Color(.29f,.46f,.43f);

            public SolarMosaic(LandscapeMesh mesh, Vector2 center, Vector2 forward,
                float scale = 1f, float floor = -.018f)
            {
                this.mesh = mesh;
                origin = center;
                along = forward.normalized * scale;
                across = Perpendicular(along);
                height = floor;
            }

            private Vector3 Point(float x, float y) => OnGround(origin + across*x + along*y, height);

            // Four bevels and a shallow crown. The visible facets are vertex
            // colors; the highest point is only 5 mm above the bed of the stone.
            private void Tile(Color stone, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                if (Vector3.Cross(b-a,c-a).y < 0f) (b,d) = (d,b);
                var p = new[] {a,b,c,d};
                var center = (a+b+c+d)*.25f;
                var peak = center + Vector3.up*.005f;
                var rim = new Vector3[4];
                for (int i=0; i<4; i++)
                    rim[i] = Vector3.Lerp(p[i],center,.18f) + Vector3.up*.003f;

                float wear = .5f+.5f*Mathf.Cos(center.x*9.1f+center.z*7.7f);
                var face = Color.Lerp(stone,slate,.14f*wear);
                var joint = Color.Lerp(slate,stone,.34f);
                for (int i=0; i<4; i++)
                {
                    int j = (i+1)%4;
                    var side = (p[j]-p[i]).normalized;
                    if (Vector3.Cross(p[j]-p[i],p[(j+1)%4]-p[j]).y <= 0f)
                        throw new BuildFailedException("Non-convex solar tessera");
                    float light = .5f+.36f*side.x-.34f*side.z;
                    var bevel = Color.Lerp(joint,ivory,.62f*light);
                    var tint = Color.Lerp(face,ivory,.23f*light);
                    mesh.Quad(p[i],p[j],rim[j],rim[i],joint,bevel);
                    mesh.Triangle(rim[i],rim[j],peak,tint,tint,face);
                }
            }

            private void Kite(float x, float y, float halfWidth, float tail, float tip, Color stone)
            {
                Tile(stone,Point(x-halfWidth,y),Point(x,y+tip),Point(x+halfWidth,y),Point(x,y-tail));
            }

            public void Sun()
            {
                // Broken arcs of tesserae join the feathers. Leave open paving
                // between rays so the motif cannot read as a circular spell.
                Kite(0,0,.37f,.37f,.37f,ivory);
                Vector3 Arc(float r,float angle) => Point(r*Mathf.Cos(angle),r*Mathf.Sin(angle));
                for (int i=0; i<16; i++)
                {
                    float a = (i+.06f)*Mathf.PI/8f;
                    float b = (i+.94f)*Mathf.PI/8f;
                    Tile(i%2==0?brass:ivory,Arc(.42f,a),Arc(.42f,b),Arc(.61f,b),Arc(.61f,a));
                    if (i%4==0 || i%4==3) continue;
                    Tile(slate,Arc(.66f,a),Arc(.66f,b),Arc(.85f,b),Arc(.85f,a));
                }
                for (int v=-1; v<=1; v+=2)
                {
                    Kite(0,v*1.13f,.19f,v*.44f,v*1.38f,brass);
                    Kite(0,v*2.83f,.096f,v*.22f,v*.28f,ivory);
                    for (int u=-1; u<=1; u+=2)
                    {
                        Vector3 F(float x,float y) => Point(x*u,y*v);
                        Tile(patina,F(.26f,.84f),F(.47f,.83f),F(.35f,1.90f),F(.25f,1.34f));
                        Tile(ivory,F(.54f,.80f),F(.78f,.63f),F(.87f,.88f),F(.65f,1.51f));
                        Tile(brass,F(.85f,.48f),F(1.21f,.54f),F(1.94f,1.36f),F(1.19f,1.03f));
                        Tile(slate,F(.70f,.18f),F(1.13f,.13f),F(1.91f,.85f),F(1.19f,.46f));
                        Tile(ivory,F(1.28f,.12f),F(1.65f,.08f),F(1.94f,.57f),F(1.65f,.38f));
                    }
                }
                for (int u=-1; u<=1; u+=2)
                    Kite(u*.94f,0,.25f,.074f,.074f,brass);
            }

            public void Bud(Color jewel)
            {
                Kite(0,-.05f,.12f,.18f,.31f,jewel);
                for (int u=-1; u<=1; u+=2)
                    Tile(brass,Point(u*.09f,.12f),Point(u*.22f,-.19f),
                        Point(u*.51f,-.17f),Point(u*.30f,.04f));
            }

            public void Feather(Color jewel, bool gateway)
            {
                Kite(0,.15f,.14f,.51f,.62f,jewel);
                Kite(0,-.54f,.078f,.14f,.12f,brass);
                for (int u=-1; u<=1; u+=2)
                {
                    Vector3 F(float x,float y) => Point(x*u,y);
                    Tile(brass,F(.20f,.34f),F(.22f,.10f),F(.89f,-.46f),F(.72f,-.11f));
                    Tile(slate,F(.16f,-.04f),F(.15f,-.25f),F(.55f,-.49f),F(.46f,-.31f));
                    if (!gateway) continue;
                    Tile(ivory,F(.23f,.54f),F(.59f,.24f),F(.90f,.14f),F(.70f,.38f));
                    Kite(u*.98f,-.08f,.072f,.14f,.16f,jewel);
                }
            }
        }

        private static void CreateSolarInlays(GameObject root, SkirmishView.Map map, Material paint)
        {
            var middle = new LandscapeMesh();
            var left = new LandscapeMesh();
            var right = new LandscapeMesh();
            var mid = map.routes[1];
            // ArenaRoute is validated by CreateThreeLaneArt before the art pass.
            Vector2 At(ArenaRoute route,int team,float distance)
            {
                var p = route.TeamAt(team,distance);
                return new Vector2(p.X,p.Y);
            }
            var crossing = At(mid,0,mid.Length*.5f);
            new SolarMosaic(middle,crossing,At(mid,0,mid.Length*.5f+1f)-crossing).Sun();

            int triangles = 0;
            void Save(string name,LandscapeMesh mesh)
            {
                triangles += mesh.Triangles.Count/3;
                PersistLandscapeCell(root,name,mesh,paint,false);
            }
            for (int team=0; team<2; team++)
            {
                var court = new LandscapeMesh();
                var jewel = team==0 ? new Color(.16f,.56f,.59f) : new Color(.78f,.36f,.16f);
                var center = At(mid,team,0);
                // The old seals have diamonds every 30 degrees. Each new bud
                // sits in the negative space between them, radii 3.13 .. 3.62.
                for (int i=0; i<12; i++)
                {
                    float a = (i+.5f)*Mathf.PI/6f;
                    var outwards = new Vector2(Mathf.Cos(a),Mathf.Sin(a));
                    new SolarMosaic(court,center+outwards*3.36f,outwards,1f,.013f).Bud(jewel);
                }
                for (int lane=0; lane<map.routes.Length; lane++)
                {
                    var route = map.routes[lane];
                    void Mark(LandscapeMesh mesh, float distance, float scale = .76f, bool gate = false)
                    {
                        var pos = At(route,team,distance);
                        var forward = At(route,team,distance+.35f) - At(route,team,distance-.35f);
                        new SolarMosaic(mesh,pos,forward,scale).Feather(jewel,gate);
                    }
                    // The inner middle towers sit closer to the court.
                    if (lane==1) Mark(court,5.43f,.82f,true);
                    else Mark(court,5.81f,1.24f,true);
                    Mark(court,11.2f);
                    if (lane==1) Mark(middle,19.15f);
                    else
                    {
                        var flank = lane==0 ? left : right;
                        Mark(flank,20.95f);
                        Mark(flank,26.1f);
                    }
                }
                Save("Solar court-"+team,court);
            }
            Save("Solar winged sun",middle);
            Save("Solar passage-left",left);
            Save("Solar passage-right",right);
            if (triangles > 5000) throw new BuildFailedException("Solar mosaic exceeds mobile budget");
            Debug.Log("SOLAR_INLAYS_OK: 5 cells, "+triangles+" triangles");
        }
    }
}
