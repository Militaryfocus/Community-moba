using System.Numerics;
using Rubezh.Simulation;

internal static class SymmetryNavigation
{
    private static Vector2 M(Vector2 v) => new(-v.Y,-v.X);
    private static bool Close(Vector2 a,Vector2 b) => Vector2.DistanceSquared(a,b)<.001f*.001f;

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
