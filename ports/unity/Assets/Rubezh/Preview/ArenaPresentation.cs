using System;
using System.Numerics;

namespace Rubezh.Preview
{
    // UI-only state. Never passed to the simulation, aim solver or replay.
    internal static class ArenaPresentation
    {
        public const int Attack = 3, Recall = 7, Retribution = 11;

        public static int SkillIcon(string heroId, int slot)
        {
            if (slot < 1 || slot > 3) return -1;
            int first = heroId switch
            {
                "ratibor" => 0, "granit" => 4, "iskra" => 8, "lada" => 12,
                "strizh" => 16, "mgla" => 19, "tikhon" => 22, "omela" => 25,
                "gorn" => 28, _ => -1
            };
            return first < 0 ? -1 : first + slot - 1;
        }

        // Upper left first. In Unity the bottom row has UV v=0.
        public static int TextureRow(int icon) => 3 - (icon % 16) / 4;

        public static int RemainingSlice(float remaining, float duration)
        {
            if (!(remaining > 0) || !(duration > 0)) return 0;
            return (int)Math.Ceiling(63.0 * Math.Min(1, remaining / duration));
        }

        internal struct Motion
        {
            private Vector2 from, to;
            private float angle, arc;
            private uint lastTick;
            public bool Valid { get; private set; }

            public void Clear() => this = default;

            public bool Confirm(Vector2 point, float heading, uint tick, bool continuous)
            {
                float delta2 = Vector2.DistanceSquared(point, to);
                bool walking = Valid && continuous && delta2 > .000001f;
                // Snap on first sight, death, recall, large dashes and frame
                // stalls. Never expose a path through a hidden part of the map.
                bool blend = Valid && continuous && lastTick + 1 == tick && delta2 <= .25f;
                from = blend ? to : point;
                to = point;
                float old = angle + arc;
                angle = blend ? old : heading;
                arc = blend ? (float)Math.IEEERemainder(heading - angle, 2.0 * Math.PI) : 0f;
                angle = (float)Math.IEEERemainder(angle, 2.0 * Math.PI);
                lastTick = tick;
                Valid = true;
                return walking;
            }

            public Vector2 Sample(float alpha, out float heading)
            {
                float t = Math.Min(1f, Math.Max(0f, alpha));
                heading = angle + t * arc;
                return Vector2.Lerp(from, to, t);
            }
        }
    }
}
