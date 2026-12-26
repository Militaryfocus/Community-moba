#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // One route is shared by the authoritative simulation, editor geometry and
    // minimap. Coordinates always run from blue base to red base.
    [Serializable]
    public sealed class ArenaRoute
    {
        [Serializable] public sealed class Point
        {
            public float x, y;
            public Vector2 Value => new Vector2(x, y);
        }

        public string id = "";
        public float lane, width;
        public Point[] points = Array.Empty<Point>();
        private float[] cumulative = Array.Empty<float>();
        public float Length => cumulative.Length == 0 ? 0f : cumulative[cumulative.Length - 1];

        public void Validate()
        {
            if (string.IsNullOrEmpty(id) || points.Length < 2 || width < 2f || !Finite(width))
                throw new ArgumentException("Invalid route metadata.");
            cumulative = new float[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                if (!Finite(points[i].x) || !Finite(points[i].y))
                    throw new ArgumentException("Non-finite route point.");
                if (i == 0) continue;
                float segment = Vector2.Distance(points[i-1].Value, points[i].Value);
                if (segment < .5f) throw new ArgumentException("Degenerate route segment.");
                cumulative[i] = cumulative[i-1] + segment;
            }
        }

        public static ArenaRoute[] ValidateThree(ArenaRoute[] routes)
        {
            if (routes.Length != 3 || !(routes[0].lane < routes[1].lane && routes[1].lane < routes[2].lane))
                throw new ArgumentException("Expected ordered left, middle and right routes.");
            var ids = new HashSet<string>();
            foreach (var route in routes)
            {
                route.Validate();
                if (!ids.Add(route.id)) throw new ArgumentException("Duplicate route id.");
                if (Vector2.Distance(route.points[0].Value, routes[0].points[0].Value) > .01f ||
                    Vector2.Distance(route.points[route.points.Length-1].Value, routes[0].points[routes[0].points.Length-1].Value) > .01f)
                    throw new ArgumentException("All lanes must connect the same bases.");
            }
            return routes;
        }

        public Vector2 At(float distance)
        {
            distance = Math.Clamp(distance, 0f, Length);
            for (int i = 1; i < cumulative.Length; i++)
                if (distance <= cumulative[i])
                    return Vector2.Lerp(points[i-1].Value, points[i].Value,
                        (distance-cumulative[i-1])/(cumulative[i]-cumulative[i-1]));
            return points[points.Length-1].Value;
        }

        public float Project(Vector2 position)
        {
            float best = float.PositiveInfinity, distance = 0f;
            for (int i = 1; i < points.Length; i++)
            {
                var a = points[i-1].Value;
                var delta = points[i].Value-a;
                float fraction = Math.Clamp(Vector2.Dot(position-a, delta)/delta.LengthSquared(), 0f, 1f);
                float error = Vector2.DistanceSquared(position, a + delta*fraction);
                if (error >= best) continue;
                best = error;
                distance = cumulative[i-1] + fraction*(cumulative[i]-cumulative[i-1]);
            }
            return distance;
        }

        public float DistanceTo(Vector2 position) => Vector2.Distance(position, At(Project(position)));
        public float TeamProgress(int team, Vector2 position) => team == 0 ? Project(position) : Length-Project(position);
        public Vector2 TeamAt(int team, float progress) => At(team == 0 ? progress : Length-progress);

        // Only one next segment is ever targeted, so turns do not get replaced
        // by a straight diagonal through jungle. Recover onto the same route.
        public Vector2 Forward(int team, Vector2 position, float limitFraction = 1f)
        {
            float progress = TeamProgress(team, position);
            float cap = Length*Math.Clamp(limitFraction, 0f, 1f);
            float wanted = Math.Min(cap, progress + 1.5f);
            if (progress >= cap) return TeamAt(team, cap);
            for (int i = 1; i < cumulative.Length-1; i++)
            {
                float corner = team == 0 ? cumulative[i] : Length-cumulative[i];
                if (corner > progress+.20f && corner < wanted) wanted = corner;
            }
            return TeamAt(team, wanted);
        }

        public static int Nearest(ArenaRoute[] routes, Vector2 point)
        {
            int best = 0;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < routes.Length; i++)
            {
                float d = routes[i].DistanceTo(point);
                if (d >= distance) continue;
                best = i; distance = d;
            }
            return best;
        }

        public static int FromLane(ArenaRoute[] routes, float lane)
        {
            int best = 0;
            for (int i = 1; i < routes.Length; i++)
                if (Math.Abs(routes[i].lane-lane) < Math.Abs(routes[best].lane-lane)) best=i;
            return best;
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
