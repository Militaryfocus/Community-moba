using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Match-plane X/Z maps to Vector2.X/Y. This layer has no Unity, physics engine or network dependency.
    public static class MapMotion
    {
        public readonly struct Circle
        {
            public readonly Vector2 Center;
            public readonly float Radius;

            public Circle(Vector2 center, float radius)
            {
                Center = center;
                Radius = radius;
            }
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
                    var radius = obstacle.Radius + bodyRadius;
                    var delta = next - obstacle.Center;
                    if (delta.LengthSquared() >= radius * radius)
                        continue;

                    moved = true;
                    var normal = delta.LengthSquared() > 0.000001f ? Unit(delta) : -Unit(step);
                    if (normal.LengthSquared() < 0.5f)
                        normal = new Vector2(0f, -1f);

                    var tangent = new Vector2(-normal.Y, normal.X);
                    var along = Vector2.Dot(step, tangent);
                    var maximumSide = 0.2f * stepLength;
                    var side = MathF.Abs(along) < maximumSide
                        ? (maximumSide - MathF.Abs(along)) * (along >= 0f ? 1f : -1f)
                        : 0f;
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
            for(float radius=.25f;radius<=Math.Max(halfExtent.X,halfExtent.Y)*2f;radius+=.25f)
                for(int i=0;i<32;i++)
                {
                    float angle=2f*MathF.PI*i/32f;
                    var candidate=Vector2.Clamp(origin+radius*new Vector2(MathF.Cos(angle),MathF.Sin(angle)),-bound,bound);
                    if(Legal(candidate,bodyRadius,obstacles,bound))return candidate;
                }
            throw new InvalidOperationException("Three-lane layout has no legal position for this body.");
        }

        internal static bool Legal(Vector2 at,float bodyRadius,IReadOnlyList<Circle> obstacles,Vector2 bound)
        {
            if(float.IsNaN(at.X)||float.IsInfinity(at.X)||float.IsNaN(at.Y)||float.IsInfinity(at.Y)||MathF.Abs(at.X)>bound.X+.0001f||
                MathF.Abs(at.Y)>bound.Y+.0001f)return false;
            for(int i=0;i<obstacles.Count;i++)
            {
                var obstacle=obstacles[i];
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
            private bool active;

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
                lastStep = 0f;
                stalled = 0;
                intent = -1;
            }

            internal Vector2 Steer(Vector2 from, Vector2 desired, float nominalStep,
                int nextIntent, float body, IReadOnlyList<Circle> obstacles, Vector2 bounds)
            {
                if (desired.LengthSquared() < .000001f || nominalStep < .001f)
                { Reset(); return desired; }
                var target = from + desired;
                if (intent != nextIntent || (active && Vector2.DistanceSquared(target,goal)>9f))
                    Reset();
                intent = nextIntent;
                if (lastStep > .001f)
                {
                    float progress = Vector2.Dot(from-lastPosition,lastDirection);
                    stalled = progress < lastStep*.25f ? stalled+1 : 0;
                }
                if (active && Vector2.DistanceSquared(from,waypoint)<.0625f) active = false;
                if (stalled >= 12)
                {
                    active = TryWaypoint(from,target,body,obstacles,bounds,out waypoint);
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

            private static bool TryWaypoint(Vector2 from, Vector2 target, float body,
                IReadOnlyList<Circle> obstacles, Vector2 bounds, out Vector2 waypoint)
            {
                waypoint=from;
                float best=float.PositiveInfinity;
                foreach(float distance in Distances)
                foreach(var direction in Directions)
                {
                    var q=from+direction*distance;
                    if (MathF.Abs(q.X)>bounds.X || MathF.Abs(q.Y)>bounds.Y ||
                        !ClearSegment(from,q,body,obstacles)) continue;
                    float score=distance+Vector2.Distance(q,target);
                    if (!ClearSegment(q,target,body,obstacles)) score+=5f;
                    if(score>=best)continue;
                    best=score;waypoint=q;
                }
                return !float.IsPositiveInfinity(best);
            }

            private static bool ClearSegment(Vector2 from, Vector2 to, float body,IReadOnlyList<Circle> obstacles)
            {
                var delta=to-from;
                float len=delta.LengthSquared();
                if(len<.000001f)return true;
                for(int i=0;i<obstacles.Count;i++)
                {
                    var o=obstacles[i];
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
