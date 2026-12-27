using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;

internal static class SymmetryNavigation
{
    private static Vector2 M(Vector2 v) => new(-v.Y,-v.X);
    private static bool Close(Vector2 a,Vector2 b) => Vector2.DistanceSquared(a,b)<.001f*.001f;

    public static void CheckGuardianTransit(Action<bool,string> check, JsonElement map, JsonElement granit,
        ArenaRoute[] routes, MapMotion.Circle[] bodies, Vector2 field)
    {
        // Use the authored middle vertex. Interpolating at half the total
        // length can move an otherwise axial command a few ulps off the axis.
        Vector2 Middle(int lane) => routes[lane].points[routes[lane].points.Length/2].Value;
        static Vector2 Point(JsonElement p) => new(p[0].GetSingle(),p[1].GetSingle());
        var target=Middle(2);
        var starts=map.GetProperty("spirit_sites").EnumerateArray().Select(Point)
            .Append(Middle(1)).Append(Middle(0)).ToArray();
        var center=Point(map.GetProperty("strazh").GetProperty("pos"));
        var open=bodies.Where(b=>b.Center!=center).ToArray();
        check(open.Length==bodies.Length-1 && starts.Length==4,"Guardian transit fixture covers both body states");
        float margin=map.GetProperty("move_margin").GetSingle();
        float radius=granit.GetProperty("body_radius").GetSingle();
        float speed=granit.GetProperty("move_speed").GetSingle();
        const float seconds=1f/MatchMotion.TickRate;
        float step=speed*seconds;
        var bounds=field-new Vector2(Math.Max(margin,radius));
        foreach(var obstacles in new[]{bodies,open})
        {
            int Travel(Vector2 from)
            {
                var p=from;
                var nav=new MapMotion.BotDetour();
                int ticks=0;
                while(ticks<1500 && Vector2.DistanceSquared(p,target)>=.64f)
                {
                    var d=nav.Steer(p,target-p,step,0,radius,obstacles,bounds-new Vector2(.1f));
                    nav.Observe(p,d,step);
                    // Preserve MatchMotion.Advance's operation order. A few
                    // ulps can change a head-on contact into a glancing hit.
                    float peak=Math.Max(Math.Abs(d.X),Math.Abs(d.Y));
                    if(peak>1f)d/=peak;
                    float lengthSquared=d.LengthSquared();
                    if(lengthSquared>1f || peak>1f)d/=MathF.Sqrt(lengthSquared);
                    if(lengthSquared>.000001f)
                        p=MapMotion.MoveConstrained(p,d*speed*seconds,radius,obstacles,field,margin);
                    if(!MapMotion.Legal(p,radius,obstacles,bounds))
                        throw new InvalidOperationException($"Illegal Guardian transit from {from} at {p}");
                    ticks++;
                }
                check(Vector2.DistanceSquared(p,target)<.64f,
                    $"Granit stuck from {from} to {target} near {p}, Guardian active={obstacles==bodies}");
                return ticks;
            }
            foreach(var start in starts)Travel(start);
            foreach(float offset in new[]{-.01f,.01f})
            {
                var from=Middle(1)+new Vector2(offset,0f);
                check(Travel(from)==Travel(M(from)),"Near-axis Guardian approaches take equal time");
            }
        }
    }

    public static void Check(Action<bool,string> check)
    {
        // Keep the original PR 118 islands even if a future map moves them.
        var wall=new Vector2(-8f,-1f);
        var bodies=new[]{new MapMotion.Circle(wall,1.8f),new MapMotion.Circle(M(wall),1.8f)};
        var start=new Vector2(-10.4f,-1f);
        var step=new Vector2(.18f,0f);
        var field=new Vector2(26.5f);
        const float radius=.55f;
        Vector2 Advance(Vector2 p,Vector2 d) =>
            MapMotion.MoveConstrained(p,d,radius,bodies,field,.5f);

        var left=Advance(start,step);
        var right=Advance(M(start),M(step));
        check(Close(M(left),right),"A head-on hit must not split mirrored trajectories by 0.072 m");
        check(Math.Abs(left.Y-start.Y)>.03f && MapMotion.Legal(left,radius,bodies,field-new Vector2(radius)) &&
            MapMotion.Legal(right,radius,bodies,field-new Vector2(radius)),"Both slides make lateral progress in legal space");
        check(Close(MapMotion.Move(M(start),M(step),radius,bodies,field,.5f),new Vector2(.964f,10.35f)),
            "Unconstrained legacy slide keeps its original winding");
        foreach(float offset in new[]{-.02f,.02f})
        {
            var glancing=new Vector2(step.X,offset);
            var slid=Advance(start,glancing);
            check(Close(M(slid),Advance(M(start),M(glancing))) && (slid.Y-start.Y)*offset>0f,
                "Nonzero tangential input determines the slide direction");
        }
        check(Close(M(Advance(wall,Vector2.Zero)),Advance(M(wall),Vector2.Zero)),
            "Repairing a stationary body at a restored obstacle center is symmetric");
        var axial=new[]{new MapMotion.Circle(Vector2.Zero,1.8f)};
        var contact=MapMotion.MoveConstrained(new Vector2(-1.7f,1.7f),new Vector2(.12f,-.12f),radius,axial,field,.5f);
        check(Close(contact,M(contact)) && MapMotion.Legal(contact,radius,axial,field-new Vector2(radius)),
            "A contact fixed by reflection has no preferred tangent");

        // On this invariant axis there is no distinct reflected command. The
        // collision solver stops, but a bot must still choose a legal path.
        var navigator=new MapMotion.BotDetour();
        var p=contact;
        var goalOnAxis=new Vector2(4f,-4f);
        for(int tick=0;tick<240 && Vector2.DistanceSquared(p,goalOnAxis)>.04f;tick++)
        {
            var d=navigator.Steer(p,goalOnAxis-p,.18f,1,radius,axial,field-new Vector2(.65f));
            navigator.Observe(p,d,.18f);
            p=MapMotion.MoveConstrained(p,d*(.18f/Math.Max(1f,d.Length())),radius,axial,field,.5f);
            if(!MapMotion.Legal(p,radius,axial,field-new Vector2(radius)))
                throw new InvalidOperationException("Axial recovery entered the obstacle");
        }
        check(Vector2.DistanceSquared(p,goalOnAxis)<=.04f,"Steering escapes dead-center axial contact");

        // A confirmed stall exercises both local waypoint and chase grid search.
        foreach(bool chase in new[]{false,true})
        {
            Vector2 Recover(Vector2 from,Vector2 goal)
            {
                var detour=new MapMotion.BotDetour();
                int ticks=chase?30:12;
                var desired=goal-from;
                for(int tick=0;tick<ticks;tick++)
                {
                    var command=detour.Steer(from,desired,.18f,1,radius,bodies,field-new Vector2(.65f),chase);
                    if(command!=desired)throw new InvalidOperationException("Recovery before its stall threshold");
                    detour.Observe(from,command,.18f);
                }
                return detour.Steer(from,desired,.18f,1,radius,bodies,field-new Vector2(.65f),chase);
            }
            var target=new Vector2(-4f,-1f);
            var first=Recover(start,target);
            var second=Recover(M(start),M(target));
            check(Math.Abs(first.Y)>.1f && Close(M(first),second),
                chase?"Mirrored chase recovers via the same grid bend":"Mirrored rotations take corresponding detours");
        }
    }
}
