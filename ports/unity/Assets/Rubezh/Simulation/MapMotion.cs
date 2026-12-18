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
            IReadOnlyList<Circle> obstacles, Vector2 halfExtent, float margin)
        {
            var next = position + step;
            var stepLength = step.Length();
            for (var pass = 0; pass < 3; pass++)
            {
                var moved = false;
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

            var bound = Vector2.Max(Vector2.Zero, halfExtent - new Vector2(margin));
            return Vector2.Clamp(next, -bound, bound);
        }

        private static Vector2 Unit(Vector2 value)
        {
            var length = value.Length();
            return length > 0f ? value / length : Vector2.Zero;
        }
    }
}
