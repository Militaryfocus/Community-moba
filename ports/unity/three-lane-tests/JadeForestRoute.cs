using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;

// These side paths describe the painted route. This fixture drives the movement
// solver along them explicitly. Canopy silhouettes and occlusion need separate QA.
internal static class JadeForestRoute
{
    private static Vector2 Point(JsonElement p) => new(p[0].GetSingle(),p[1].GetSingle());
    private static Vector2 Mirror(Vector2 p) => new(-p.Y,-p.X);
    private static bool Close(Vector2 a,Vector2 b) => Vector2.DistanceSquared(a,b)<.001f*.001f;

    public static void CheckPath(Action<bool,string> check,JsonElement map,ArenaRoute[] routes,
        MapMotion.Circle[] bodies,MatchMotion motion,JsonElement granit)
    {
        var trails=map.GetProperty("side_paths").EnumerateArray().ToDictionary(p=>p.GetProperty("id").GetString()!);
        var sites=map.GetProperty("spirit_sites").EnumerateArray().Select(Point).ToArray();
        var camps=map.GetProperty("side_camps").GetProperty("sites").EnumerateArray()
            .Where(s=>s.GetProperty("reward").GetString()=="special").Select(s=>Point(s.GetProperty("center"))).ToArray();
        float radius=granit.GetProperty("body_radius").GetSingle();
        float step=granit.GetProperty("move_speed").GetSingle()/MatchMotion.TickRate;

        Vector2[] Trace(int side)
        {
            Vector2[] Trail(string name) => trails[name+side].GetProperty("points").EnumerateArray().Select(Point).ToArray();
            float HalfWidth(string name) => trails[name+side].GetProperty("width").GetSingle()*.5f;
            var ford=Trail("ford");
            var grove=Trail("grove");
            var ruin=Trail("ruin");
            var b=map.GetProperty("brushes").EnumerateArray().Single(o=>o.GetProperty("group").GetInt32()==side+1);
            var brush=new OfflineSkirmish.Brush(Point(b.GetProperty("pos")),Point(b.GetProperty("radii")));
            check(routes[ArenaRoles.Route(ArenaRole.Mid)].DistanceTo(ford[0])<.001f &&
                !brush.Contains(ford[1]) && brush.Contains(ford[2]) && !brush.Contains(ford[3]),
                $"ford{side} leaves Mid and crosses its brush");
            // The trail fork and the special camp share an authored point.
            check(Close(ford[5],grove[4]) && camps.Any(c=>Close(c,ford[5])),
                $"ford{side} and grove{side} meet at the special camp");
            check(Close(ruin[^1],(sites[0]+sites[1])*.5f) &&
                routes[ArenaRoles.Route(ArenaRole.Exp)].DistanceTo(ruin[0])<.001f,
                $"ruin{side} links the Spirit basin to EXP");
            foreach(var site in sites)
                check(Close(motion.ForceOtherBody(grove[^1],site-grove[^1],Vector2.Distance(site,grove[^1]),radius),site),
                    $"grove{side} reaches Spirit site {site}");

            var path=ford.Take(6).Concat(grove.Skip(5)).Concat(ruin.Reverse()).ToArray();
            int basin=path.Length-ruin.Length;
            var position=path[0];
            for(int i=1;i<path.Length;i++)
            {
                var a=path[i-1];var z=path[i];
                // Check the whole painted strip between vertices. The short
                // connector through open water has no painted path of its own.
                float half=i==basin?radius:HalfWidth(i<=5?"ford":i<basin?"grove":"ruin");
                bool Clear(MapMotion.Circle o) => !o.BlocksMovement ||
                    float.IsPositiveInfinity(MapMotion.SegmentEntry(a,z,o.Center,o.Radius+half));
                check(half>=radius && bodies.All(Clear),$"Blocked path {side} at {a} -> {z}");
                int ticks=(int)MathF.Ceiling(Vector2.Distance(a,z)/step);
                for(int tick=0;tick<ticks;tick++)
                {
                    var delta=z-position;
                    position=motion.MoveOtherBody(position,delta.Length()>step?Vector2.Normalize(delta)*step:delta,radius);
                }
                check(Close(position,z),$"Granit deviated on path {side} near {z}");
            }
            return path;
        }

        var blue=Trace(0);var red=Trace(2);
        check(blue.Length==red.Length && blue.Select(Mirror).Zip(red,Close).All(same=>same),
            "Mid to EXP through the Spirit basin reflects across the neutral axis");
        foreach(var (name,width) in new[]{("ford",4.26f),("grove",4.14f),("ruin",4.03f)})
            check(trails[name+"0"].GetProperty("width").GetSingle()==width &&
                trails[name+"2"].GetProperty("width").GetSingle()==width,
                $"Both {name} paths keep their v4 width of {width} m");
    }

    // Invoked on each side immediately before and after the real BuildingDestroyed callback.
    public static void CheckGap(Action<bool,string> check,MatchMotion motion,MapMotion.Circle tower,
        MapMotion.Circle[] rocks,float small,float large,bool destroyed)
    {
        var rock=rocks.MinBy(o=>Vector2.Distance(o.Center,tower.Center)-o.Radius);
        var delta=tower.Center-rock.Center;
        float gap=delta.Length()-tower.Radius-rock.Radius;
        check(Math.Abs(gap-.870355f)<.001f && gap<2*small &&
            rocks.Any(o=>Close(o.Center,Mirror(rock.Center)) && o.Radius==rock.Radius),
            $"Mirrored Mid T2 gap at {tower.Center}: {gap} m");
        var axis=Vector2.Normalize(delta);
        // Keep 5 cm of extra clearance from the permanent rock while crossing
        // the former tower footprint. Both endpoints must be legal in either state.
        foreach(float radius in new[]{small,large})
        foreach(float sign in new[]{-1f,1f})
        {
            var mid=rock.Center+axis*(rock.Radius+radius+.05f);
            var tangent=new Vector2(-axis.Y,axis.X)*sign;
            var a=mid-tangent*2.5f;var b=mid+tangent*2.5f;
            check(motion.IsBodyLegal(a,radius) && motion.IsBodyLegal(b,radius) &&
                !motion.IsBodyLegal(rock.Center,radius),"Mid T2 crossing has legal ends and a solid rock");
            var trace=motion.ForceOtherBody(a,tangent,5f,radius);
            var walk=a;
            for(int i=0;i<32;i++)
                walk=motion.MoveOtherBody(walk,tangent*(5f/32),radius);
            bool Expected(Vector2 p) => destroyed?Close(p,b):Vector2.Dot(p-mid,tangent)<0f;
            check(motion.IsBodyLegal(mid,radius)==destroyed &&
                Expected(trace) && Expected(walk) && motion.IsBodyLegal(walk,radius),
                $"Mid T2 trace and walk at {tower.Center}, radius {radius}, destroyed={destroyed}");
        }
    }
}
