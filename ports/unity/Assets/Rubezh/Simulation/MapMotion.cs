using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Match-plane X/Z maps to Vector2.X/Y. This layer has no Unity, physics engine or network dependency.
    public static class MapMotion
    {
        public enum AbilityTravel { GroundSlide, GroundStop, Leap, Phase, Teleport, Flight }
        private enum TraceChannel { Ground, Leap, Phase, Flight, Vision, Projectile }

        [Serializable]
        public sealed class ObstacleRules
        {
            public bool blocks_movement = true, blocks_vision, blocks_projectile;
            public bool allows_dash, allows_teleport, allows_flight, is_destructible, is_decorative;
        }

        public readonly struct Circle
        {
            public readonly Vector2 Center;
            public readonly float Radius;
            public readonly bool BlocksMovement, BlocksVision, BlocksProjectile;
            public readonly bool AllowsDash, AllowsTeleport, AllowsFlight, IsDestructible, IsDecorative;

            public Circle(Vector2 center, float radius, ObstacleRules? rules = null)
            {
                if (float.IsNaN(radius) || float.IsInfinity(radius) || radius <= 0f ||
                    float.IsNaN(center.X) || float.IsInfinity(center.X) ||
                    float.IsNaN(center.Y) || float.IsInfinity(center.Y))
                    throw new ArgumentOutOfRangeException(nameof(radius));
                Center = center; Radius = radius;
                BlocksMovement = rules?.blocks_movement ?? true;
                BlocksVision = rules?.blocks_vision ?? false;
                BlocksProjectile = rules?.blocks_projectile ?? false;
                AllowsDash = rules?.allows_dash ?? false;
                AllowsTeleport = rules?.allows_teleport ?? false;
                AllowsFlight = rules?.allows_flight ?? false;
                IsDestructible = rules?.is_destructible ?? false;
                IsDecorative = rules?.is_decorative ?? false;
                if (IsDecorative && (BlocksMovement || BlocksVision || BlocksProjectile || IsDestructible ||
                    AllowsDash || AllowsTeleport || AllowsFlight))
                    throw new ArgumentException("Decorations cannot alter map mechanics.");
                if (!BlocksMovement && (AllowsDash || AllowsTeleport || AllowsFlight))
                    throw new ArgumentException("A crossing exception requires a movement blocker.");
            }
        }

        public static AbilityTravel ParseTravel(string mode) => mode switch
        {
            "" or "slide" => AbilityTravel.GroundSlide,
            "ground_stop" => AbilityTravel.GroundStop,
            "leap" => AbilityTravel.Leap,
            "phase" => AbilityTravel.Phase,
            "teleport" => AbilityTravel.Teleport,
            "flight" => AbilityTravel.Flight,
            _ => throw new ArgumentException("Unknown ability travel: " + mode)
        };

        // Earliest entry into a circle along an exact segment. Starting on
        // its surface and moving away does not count as a collision.
        internal static float SegmentEntry(Vector2 from, Vector2 to, Vector2 center, float radius)
        {
            var delta = to-from;
            var offset = from-center;
            float a = delta.LengthSquared(), c = offset.LengthSquared()-radius*radius;
            if (c < -.00001f) return 0f;
            if (a < .00000001f) return float.PositiveInfinity;
            float b = Vector2.Dot(offset,delta);
            if (b >= 0f) return float.PositiveInfinity;
            float discriminant = b*b-a*c;
            if (discriminant <= 0f) return float.PositiveInfinity;
            float entry = (-b-MathF.Sqrt(discriminant))/a;
            return entry >= -0.0001f && entry <= 1f ? Math.Max(0f,entry) : float.PositiveInfinity;
        }

        private static bool Blocks(Circle o,TraceChannel channel) => channel switch
        {
            TraceChannel.Vision => o.BlocksVision,
            TraceChannel.Projectile => o.BlocksProjectile,
            TraceChannel.Leap => o.BlocksMovement && !o.AllowsDash,
            TraceChannel.Phase => o.BlocksMovement && !o.AllowsTeleport,
            TraceChannel.Flight => o.BlocksMovement && !o.AllowsFlight,
            _ => o.BlocksMovement
        };

        private static float FirstEntry(Vector2 from,Vector2 to,float body,IReadOnlyList<Circle> obstacles,TraceChannel channel)
        {
            float best=float.PositiveInfinity;
            for(int i=0;i<obstacles.Count;i++)
            {
                var o=obstacles[i];
                if(!Blocks(o,channel))continue;
                float radius=o.Radius+body;
                if(channel is TraceChannel.Ground or TraceChannel.Leap or TraceChannel.Phase or TraceChannel.Flight)
                    radius=Math.Max(0f,radius-.0001f);
                best=Math.Min(best,SegmentEntry(from,to,o.Center,radius));
            }
            return best;
        }

        internal static bool ClearSight(Vector2 from,Vector2 to,IReadOnlyList<Circle> obstacles) =>
            float.IsPositiveInfinity(FirstEntry(from,to,0f,obstacles,TraceChannel.Vision));
        internal static float ProjectileEntry(Vector2 from,Vector2 to,float radius,IReadOnlyList<Circle> obstacles) =>
            FirstEntry(from,to,radius,obstacles,TraceChannel.Projectile);

        // A ground charge follows its aim ray, never slides around a wall.
        // Leap/phase ignore only the explicitly crossable terrain and still
        // require a free landing inside the original range/field.
        internal static Vector2 AbilityDestination(Vector2 from,Vector2 direction,float distance,float body,
            IReadOnlyList<Circle> obstacles,Vector2 halfExtent,float margin,AbilityTravel travel)
        {
            if (distance<=0f || float.IsInfinity(distance) || float.IsNaN(distance)) return from;
            var unit=Unit(direction);
            if(unit.LengthSquared()<.5f)return from;
            var bound=Vector2.Max(Vector2.Zero,halfExtent-new Vector2(Math.Max(margin,body)));
            var target=from+unit*distance;
            var delta=target-from;
            float fraction=1f;
            if(delta.X>0f)fraction=Math.Min(fraction,(bound.X-from.X)/delta.X);
            else if(delta.X<0f)fraction=Math.Min(fraction,(-bound.X-from.X)/delta.X);
            if(delta.Y>0f)fraction=Math.Min(fraction,(bound.Y-from.Y)/delta.Y);
            else if(delta.Y<0f)fraction=Math.Min(fraction,(-bound.Y-from.Y)/delta.Y);
            var channel=travel==AbilityTravel.Leap?TraceChannel.Leap:travel is AbilityTravel.Phase or AbilityTravel.Teleport?TraceChannel.Phase:
                travel==AbilityTravel.Flight?TraceChannel.Flight:TraceChannel.Ground;
            float entry=FirstEntry(from,target,body,obstacles,channel);
            const float skin=.001f;
            if(!float.IsPositiveInfinity(entry))fraction=Math.Min(fraction,entry-skin/distance);
            fraction=Math.Clamp(fraction,0f,1f);
            // If the leap aims inside a crossable wall, retreat to the start
            // of that wall's intersection; never extend range to the far side.
            for(int pass=0;pass<=obstacles.Count;pass++)
            {
                var landing=from+delta*fraction;
                if(Legal(landing,body,obstacles,bound))return landing;
                float retreat=fraction;
                for(int i=0;i<obstacles.Count;i++)
                {
                    var o=obstacles[i];
                    if(!o.BlocksMovement||Vector2.DistanceSquared(landing,o.Center)>=(o.Radius+body)*(o.Radius+body))continue;
                    float at=SegmentEntry(from,target,o.Center,o.Radius+body);
                    if(!float.IsPositiveInfinity(at))retreat=Math.Min(retreat,Math.Max(0f,at-skin/distance));
                }
                if(retreat>=fraction)break;
                fraction=retreat;
            }
            return from; // Match setup and previous movement guarantee legal origin.
        }

        // The three-lane map exchanges bases by (x,z) -> (-z,-x).
        // Reversing this frame reverses the winding of the tangent and
        // the search order of otherwise equally good detours. Use geometry
        // alone so the same rule applies to heroes, waves and neutrals.
        private static Vector2 Mirror(Vector2 v) => new Vector2(-v.Y,-v.X);
        private static int Winding(Vector2 from,Vector2 direction)
        {
            float half = from.X+from.Y;
            if (half == 0f) half = direction.X+direction.Y;
            return half < 0f ? 1 : half > 0f ? -1 : 0;
        }

        // Port of ArenaSim._move_body; keep constants and obstacle visitation order paired with Godot.
        public static Vector2 Move(Vector2 position, Vector2 step, float bodyRadius,
            IReadOnlyList<Circle> obstacles, Vector2 halfExtent, float margin, bool constrained = false)
        {
            var bound = Vector2.Max(Vector2.Zero, halfExtent - new Vector2(constrained ? Math.Max(margin,bodyRadius) : margin));
            var next = position + step;
            var stepLength = step.Length();
            bool moved = false;
            for (var pass = 0; pass < 3; pass++)
            {
                moved = false;
                for (var i = 0; i < obstacles.Count; i++)
                {
                    var obstacle = obstacles[i];
                    if (!obstacle.BlocksMovement) continue;
                    var radius = obstacle.Radius + bodyRadius;
                    var delta = next - obstacle.Center;
                    if (delta.LengthSquared() >= radius * radius)
                        continue;

                    moved = true;
                    var normal = delta.LengthSquared() > 0.000001f ? Unit(delta) : -Unit(step);
                    if (normal.LengthSquared() < 0.5f)
                        normal = constrained ? Vector2.Normalize(new Vector2(1f,-1f)) : new Vector2(0f,-1f);

                    var tangent = new Vector2(-normal.Y, normal.X);
                    var along = Vector2.Dot(step, tangent);
                    var maximumSide = 0.2f * stepLength;
                    // A head-on hit has no preferred tangent. If both origin
                    // and command lie on the mirror axis, keep the contact
                    // on that axis, leaving any route choice to steering.
                    float side = 0f;
                    if (MathF.Abs(along) < maximumSide)
                    {
                        float sign = constrained && along == 0f
                            ? Winding(position,step) : (along >= 0f ? 1f : -1f);
                        side = (maximumSide-MathF.Abs(along))*sign;
                    }
                    next = obstacle.Center + normal * radius + tangent * side;

                    var projected = next - obstacle.Center;
                    var distanceSquared = projected.LengthSquared();
                    if (distanceSquared < radius * radius && distanceSquared > 0.000001f)
                        next = obstacle.Center + Unit(projected) * radius;
                }

                if (!moved)
                    break;
            }

            var clamped=Vector2.Clamp(next,-bound,bound);
            // Preserve the established solver on ordinary ticks. Extra
            // validation is required only after clipping or an exhausted pass.
            if(!constrained || (!moved && clamped==next) || Legal(clamped,bodyRadius,obstacles,bound))return clamped;
            return RepairPosition(position,clamped,bodyRadius,obstacles,bound,halfExtent);
        }

        // The authored three-lane arena adds strict final-position validity
        // without changing the historical Godot-parity solver. A projection
        // followed by a boundary clamp can otherwise leave a hero inside a
        // tower, and overlapping obstacles can exhaust three solver passes.
        internal static Vector2 MoveConstrained(Vector2 position, Vector2 step, float bodyRadius,
            IReadOnlyList<Circle> obstacles, Vector2 halfExtent, float margin) =>
            Move(position,step,bodyRadius,obstacles,halfExtent,margin,true);

        // A leash and a solid body are independent constraints. Applying
        // the radial projection after collision resolution can invalidate
        // the endpoint. Keep the existing result where it is lawful; on a
        // seam, retry the intended displacement with a straight swept stop.
        internal static Vector2 MoveWithinLeash(Vector2 position,Vector2 step,float bodyRadius,
            IReadOnlyList<Circle> obstacles,Vector2 halfExtent,float margin,Vector2 center,float leash)
        {
            var bound=Vector2.Max(Vector2.Zero,halfExtent-new Vector2(Math.Max(margin,bodyRadius)));
            float limit=leash*leash;
            bool Allowed(Vector2 p)=>Vector2.DistanceSquared(p,center)<=limit&&Legal(p,bodyRadius,obstacles,bound);
            var solved=MoveConstrained(position,step,bodyRadius,obstacles,halfExtent,margin);
            var offset=solved-center;
            float length=offset.Length();
            var clipped=center+(length>leash?offset*(leash/length):offset);
            if(clipped==solved&&Vector2.DistanceSquared(clipped,center)<=limit)return clipped;
            if(Allowed(clipped))return clipped;
            if(length>leash)
            {
                // Floating-point rounding at the circle edge must not
                // trigger a spurious return or reinsert the body into a wall.
                var inset=center+offset*(Math.Max(0f,leash-.0001f)/length);
                if(Allowed(inset))return inset;
            }
            if(!Allowed(position))
                throw new InvalidOperationException("Chase starts outside legal camp space.");
            var aimed=position+step;
            var ray=aimed-center;
            if(ray.LengthSquared()>limit)
                aimed=center+Unit(ray)*Math.Max(0f,leash-.0001f);
            var displacement=aimed-position;
            var fallback=AbilityDestination(position,displacement,displacement.Length(),bodyRadius,
                obstacles,halfExtent,margin,AbilityTravel.GroundStop);
            return Allowed(fallback)?fallback:position;
        }

        private static Vector2 RepairPosition(Vector2 position,Vector2 next,float bodyRadius,
            IReadOnlyList<Circle> obstacles,Vector2 bound,Vector2 halfExtent)
        {
            // Retreat along the proposed displacement to the last valid
            // position. This runs only on a contested obstacle/boundary seam.
            if(Legal(position,bodyRadius,obstacles,bound))
            {
                var safe=position;
                float lo=0f,hi=1f;
                for(int i=0;i<12;i++)
                {
                    float t=(lo+hi)*.5f;
                    var candidate=Vector2.Lerp(position,next,t);
                    if(Legal(candidate,bodyRadius,obstacles,bound)){lo=t;safe=candidate;}
                    else hi=t;
                }
                return safe;
            }
            // Only invalid externally seeded positions can reach this branch;
            // deterministically find a nearby legal point instead of trapping
            // a spawn/dash inside terrain. No normal movement uses this scan.
            var origin=Vector2.Clamp(position,-bound,bound);
            bool mirror=Winding(origin,next-origin)<0;
            for(float radius=.25f;radius<=Math.Max(halfExtent.X,halfExtent.Y)*2f;radius+=.25f)
                for(int i=0;i<32;i++)
                {
                    float angle=2f*MathF.PI*i/32f;
                    var direction=new Vector2(MathF.Cos(angle),MathF.Sin(angle));
                    var candidate=Vector2.Clamp(origin+radius*(mirror?Mirror(direction):direction),-bound,bound);
                    if(Legal(candidate,bodyRadius,obstacles,bound))return candidate;
                }
            throw new InvalidOperationException("Three-lane layout has no legal position for this body.");
        }

        internal static Vector2 RepairDisplacement(Vector2 start,Vector2 end,Vector2 incoming,float body,
            IReadOnlyList<Circle> obstacles,Vector2 bound)
        {
            if(Legal(end,body,obstacles,bound))return end;
            foreach(var wall in obstacles)
            {
                if(!wall.BlocksMovement||Vector2.DistanceSquared(wall.Center,end)>=(body+wall.Radius)*(body+wall.Radius))continue;
                var side=Unit(start-wall.Center);
                if(side.LengthSquared()<.5f)side=-Unit(incoming);
                if(side.LengthSquared()<.5f)side=Vector2.UnitX;
                var radial=Unit(end-wall.Center);
                if(Vector2.Dot(radial,side)<=0)radial=side;
                for(int k=0;k<=24;k++)
                {
                    float angle=((k+1)/2)*(k%2==1?1:-1)*MathF.PI/12;
                    var normal=radial*MathF.Cos(angle)+new Vector2(-radial.Y,radial.X)*MathF.Sin(angle);
                    if(Vector2.Dot(normal,side)<0)continue;
                    var at=wall.Center+normal*(wall.Radius+body+.0001f);
                    if(Vector2.DistanceSquared(at,end)<=4*body*body&&Legal(at,body,obstacles,bound))return at;
                }
            }
            return start;
        }

        internal static bool Legal(Vector2 at,float bodyRadius,IReadOnlyList<Circle> obstacles,Vector2 bound)
        {
            if(float.IsNaN(at.X)||float.IsInfinity(at.X)||float.IsNaN(at.Y)||float.IsInfinity(at.Y)||MathF.Abs(at.X)>bound.X+.0001f||
                MathF.Abs(at.Y)>bound.Y+.0001f)return false;
            for(int i=0;i<obstacles.Count;i++)
            {
                var obstacle=obstacles[i];
                if (!obstacle.BlocksMovement) continue;
                float radius=Math.Max(0f,obstacle.Radius+bodyRadius-.0001f);
                if(Vector2.DistanceSquared(at,obstacle.Center)<radius*radius)return false;
            }
            return true;
        }

        // Bot-only recovery for narrow passages between overlapping bodies.
        // No search or allocation on ordinary ticks: try a bounded local
        // waypoint only after sustained lack of forward progress.
        internal sealed class BotDetour
        {
            private static readonly Vector2[] Directions = MakeDirections();
            private static readonly float[] Distances = { 2f, 3.5f, 5f, 7f };
            private Vector2 lastPosition, lastDirection, waypoint, goal;
            private float lastStep;
            private int stalled, intent = -1;
            // Lifetime diagnostic, independent of consecutive-stall resets.
            internal uint BlockedTicks { get; private set; }
            private bool active;
            // Allocate scratch space on the first difficult turn only.
            private int[]? frontier, predecessor, distanceField;
            private Vector2[]? bends;
            private int remainingBends;

            private static Vector2[] MakeDirections()
            {
                var values = new Vector2[24];
                for (int i = 0; i < values.Length; i++)
                {
                    float angle = i * 2f * MathF.PI / values.Length;
                    values[i] = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                }
                return values;
            }

            internal void Reset()
            {
                active = false;
                remainingBends = 0;
                lastStep = 0f;
                stalled = 0;
                intent = -1;
            }

            internal Vector2 Steer(Vector2 from, Vector2 desired, float nominalStep,
                int nextIntent, float body, IReadOnlyList<Circle> obstacles, Vector2 bounds, bool stationaryOnly=false)
            {
                if (desired.LengthSquared() < .000001f || nominalStep < .001f)
                { Reset(); return desired; }
                var target = from + desired;
                if (intent != nextIntent || (active && Vector2.DistanceSquared(target,goal)>9f))
                    Reset();
                intent = nextIntent;
                if (lastStep > .001f)
                {
                    var traveled=from-lastPosition;
                    float progress = Vector2.Dot(traveled,lastDirection);
                    // In combat, only recover from an actual near-stationary
                    // collision. Do not reinterpret ordinary strafing/chasing.
                    bool blocked=stationaryOnly ?
                        traveled.LengthSquared()<lastStep*lastStep*.01f &&
                        !ClearSegment(lastPosition,lastPosition+lastDirection*lastStep,body,obstacles) :
                        progress < lastStep*.25f;
                    if (blocked) BlockedTicks++;
                    stalled = blocked ? stalled+1 : 0;
                }
                bool arrived=active && Vector2.DistanceSquared(from,waypoint)<.0625f;
                if(arrived)
                {
                    active=false;
                    if(!stationaryOnly && remainingBends>0 && bends!=null)
                    {
                        // Retain the remaining corners, otherwise a straight
                        // command at this bend goes right back into the pocket.
                        while(remainingBends>0 && Vector2.DistanceSquared(from,bends[remainingBends-1])<.0625f)
                            remainingBends--;
                        for(int k=0;k<remainingBends;k++)
                        {
                            if(!ClearSegment(from,bends[k],body,obstacles))continue;
                            waypoint=bends[k];remainingBends=k;active=true;break;
                        }
                    }
                }
                if (stalled >= (stationaryOnly ? 30 : 12) ||
                    (stationaryOnly && arrived && !ClearSegment(from,target,body,obstacles)))
                {
                    remainingBends=0;
                    active = stationaryOnly ? TryChaseWaypoint(from,target,body,obstacles,bounds,out waypoint) :
                        TryWaypoint(from,target,body,obstacles,bounds,out waypoint);
                    goal = target;
                    stalled = 0;
                }
                return active ? waypoint-from : desired;
            }

            // Record the actual command, after tower/lair guardrails have
            // applied, so a deliberate wait is not misclassified as a jam.
            internal void Observe(Vector2 from, Vector2 command, float nominalStep)
            {
                float magnitude=command.Length();
                if (magnitude < .001f || nominalStep < .001f) { Reset(); return; }
                lastPosition=from;
                lastDirection=command/magnitude;
                lastStep=nominalStep*Math.Min(1f,magnitude);
            }

            private bool TryWaypoint(Vector2 from, Vector2 target, float body,
                IReadOnlyList<Circle> obstacles, Vector2 bounds, out Vector2 waypoint)
            {
                waypoint=from;
                float best=float.PositiveInfinity;
                bool mirror=Winding(from,target-from)<0;
                foreach(float distance in Distances)
                foreach(var direction in Directions)
                {
                    var q=from+(mirror?Mirror(direction):direction)*distance;
                    if (MathF.Abs(q.X)>bounds.X || MathF.Abs(q.Y)>bounds.Y ||
                        !ClearSegment(from,q,body,obstacles)) continue;
                    float score=distance+Vector2.Distance(q,target);
                    // Farther along a rotation, another wall can obscure the
                    // destination even after the current ridge is cleared.
                    // Score the next leg independently of that distant wall.
                    var next = target-q;
                    float remaining = next.Length();
                    var onward = remaining>9f ? q+next*(9f/remaining) : target;
                    if (remaining>Vector2.Distance(from,target)+.5f || !ClearSegment(q,onward,body,obstacles)) continue;
                    if (remaining>9f && !ClearSegment(q,target,body,obstacles)) score+=.7f;
                    if(score>=best)continue;
                    best=score;waypoint=q;
                }
                return !float.IsPositiveInfinity(best) || TryChaseWaypoint(from,target,body,obstacles,bounds,out waypoint,true);
            }

            // For corners that require multiple turns, search a bounded local grid for
            // an actual unobstructed continuation, not a waypoint that sends
            // the actor back into the same concave pocket.
            private bool TryChaseWaypoint(Vector2 from,Vector2 target,float body,
                IReadOnlyList<Circle> obstacles,Vector2 bounds,out Vector2 waypoint,bool local=false)
            {
                const int radius=14, width=radius*2+1, count=width*width;
                const float spacing=.5f;
                int start=radius*width+radius;
                var parent=predecessor??=new int[count];Array.Fill(parent,-2);parent[start]=-1;
                var depth=distanceField??=new int[count];var queue=frontier??=new int[count];int head=0,tail=0;queue[tail++]=start;
                // Keep queue and predecessor order in a common local grid.
                bool mirror=Winding(from,target-from)<0;
                Vector2 Point(int index)
                {
                    var delta=new Vector2(index%width-radius,index/width-radius)*spacing;
                    return from+(mirror?Mirror(delta):delta);
                }
                float best=float.PositiveInfinity;int finish=-1;
                while(head<tail)
                {
                    int at=queue[head++];var p=Point(at);
                    float cost=depth[at]*spacing+Vector2.Distance(p,target);
                    var next=target-p;
                    var onward=local && next.LengthSquared()>81f?p+Vector2.Normalize(next)*9f:target;
                    if(at!=start && cost<best && (!local || next.LengthSquared()<=Vector2.DistanceSquared(from,target)) && ClearSegment(p,onward,body,obstacles))
                    {best=cost;finish=at;}
                    if(local && finish>=0 && depth[at]>depth[finish]+2)break;
                    if(depth[at]*spacing>best)continue;
                    for(int dy=-1;dy<=1;dy++)
                    for(int dx=-1;dx<=1;dx++)
                    {
                        if(dx==0&&dy==0)continue;
                        int x=at%width+dx,y=at/width+dy;
                        if(x<0||x>=width||y<0||y>=width)continue;
                        int n=y*width+x;if(parent[n]!=-2)continue;
                        var q=Point(n);
                        if(!Legal(q,body,obstacles,bounds) || !ClearSegment(p,q,body,obstacles))continue;
                        parent[n]=at;depth[n]=depth[at]+1;queue[tail++]=n;
                    }
                }
                waypoint=from;
                if(finish<0)
                {
                    // A body touching a round obstacle exactly on the mirror
                    // axis has no slide direction. A narrow exit may also fall
                    // between grid samples. Only after a failed search, try
                    // one clear sideways step before resuming the original aim.
                    var forward=target-from;
                    if(Winding(from,forward)!=0 || forward.LengthSquared()<=spacing*spacing)return false;
                    var step=Unit(forward)*spacing;
                    if(ClearSegment(from,from+step,body,obstacles))return false;
                    var tangent=new Vector2(-step.Y,step.X);
                    for(int side=1;side>=-1;side-=2)
                    {
                        var q=from+side*tangent;
                        if(!Legal(q,body,obstacles,bounds) || !ClearSegment(from,q,body,obstacles))continue;
                        waypoint=q;
                        return true;
                    }
                    return false;
                }
                // Farthest point on the discovered path reachable without
                // cutting a corner. The next recovery step re-plans if needed.
                for(int at=finish;at!=start;at=parent[at])
                {
                    var q=Point(at);
                    if(ClearSegment(from,q,body,obstacles)){waypoint=q;return true;}
                    if(local)
                    {
                        bends??=new Vector2[count];
                        bends[remainingBends++]=q;
                    }
                }
                return false;
            }

            private static bool ClearSegment(Vector2 from, Vector2 to, float body,IReadOnlyList<Circle> obstacles)
            {
                var delta=to-from;
                float len=delta.LengthSquared();
                if(len<.000001f)return true;
                for(int i=0;i<obstacles.Count;i++)
                {
                    var o=obstacles[i];
                    if(!o.BlocksMovement)continue;
                    float f=Math.Clamp(Vector2.Dot(o.Center-from,delta)/len,0f,1f);
                    float radius=o.Radius+body;
                    float tolerance=Math.Max(0f,radius-.015f);
                    if(Vector2.DistanceSquared(from+delta*f,o.Center)>=tolerance*tolerance)continue;
                    // Current collision solver can leave a body fractionally
                    // overlapping two circles; it must be allowed to exit.
                    if(f<.001f&&Vector2.DistanceSquared(to,o.Center)>radius*radius)continue;
                    return false;
                }
                return true;
            }
        }

        private static Vector2 Unit(Vector2 value)
        {
            var length = value.Length();
            return length > 0f ? value / length : Vector2.Zero;
        }
    }
}
