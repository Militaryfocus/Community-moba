using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Match-tick timing shared by targeted and ground-based skills. No Unity frame clocks.
    public static class SkillTiming
    {
        public readonly struct TargetSpec
        {
            public readonly float Range, Damage, Stun, Cooldown;

            public TargetSpec(float range, float damage, float stun, float cooldown)
            {
                if (!Finite(range) || !(range > 0) || !Finite(damage) || damage < 0 ||
                    !Finite(stun) || stun < 0 || !Finite(cooldown) || !(cooldown > 0))
                    throw new ArgumentOutOfRangeException(nameof(range));
                Range = range; Damage = damage; Stun = stun; Cooldown = cooldown;
            }
        }

        public readonly struct FieldSpec
        {
            public readonly float Range, Place, Radius, Damage, Windup, Duration, Cooldown;

            public FieldSpec(float range, float place, float radius, float damage, float windup, float duration, float cooldown)
            {
                if (!Finite(cooldown) || !(cooldown > 0)) throw new ArgumentOutOfRangeException(nameof(cooldown));
                Range = range; Place = place; Radius = radius; Damage = damage;
                Windup = windup; Duration = duration; Cooldown = cooldown;
            }
        }

        public readonly struct Field
        {
            public readonly Vector2 Center;
            public readonly float Radius, DamagePerTick;
            public readonly uint StartsAt, EndsBefore;

            private Field(Vector2 center, float radius, float damagePerTick, uint startsAt, uint endsBefore)
            {
                Center = center;
                Radius = radius;
                DamagePerTick = damagePerTick;
                StartsAt = startsAt;
                EndsBefore = endsBefore;
            }

            public bool Active(uint tick) => tick >= StartsAt && tick < EndsBefore;
            internal Field WithCenter(Vector2 center)=>new Field(center,Radius,DamagePerTick,StartsAt,EndsBefore);
            internal Field Rebase(uint tick)=>new Field(Center,Radius,DamagePerTick,tick,tick+(EndsBefore-StartsAt));
            public bool Contains(Vector2 position) => Vector2.DistanceSquared(position, Center) <= Radius * Radius;

            public static Field Place(uint castTick, Vector2 origin, float facing, float range,
                float placeFraction, float radius, float damage, float windup, float duration,
                Vector2 halfExtent, float margin, Vector2? aim = null)
            {
                if (!Finite(range) || !(range > 0) || !Finite(radius) || !(radius > 0) ||
                    !Finite(damage) || damage < 0f || !Finite(placeFraction) || placeFraction < 0f ||
                    !Finite(windup) || windup < 0f || !Finite(duration) || !(duration > 0f))
                    throw new ArgumentOutOfRangeException(nameof(range), "Invalid area-skill data.");

                var direction = new Vector2(MathF.Cos(facing), MathF.Sin(facing));
                var fraction = placeFraction;
                if (aim.HasValue && Finite(aim.Value.X) && Finite(aim.Value.Y))
                {
                    if (placeFraction > 0f)
                        fraction = Math.Min(1f, aim.Value.Length());
                    var largest = Math.Max(Math.Abs(aim.Value.X), Math.Abs(aim.Value.Y));
                    if (aim.Value.LengthSquared() >= .000001f && largest > 0f)
                        direction = Vector2.Normalize(aim.Value / largest);
                }

                var limit = Vector2.Max(Vector2.Zero, halfExtent - new Vector2(margin));
                var center = Vector2.Clamp(origin + direction * range * fraction, -limit, limit);
                var start = castTick + Ticks(windup);
                return new Field(center, radius, damage / Math.Max(.01f, duration) / MatchMotion.TickRate,
                    start, start + Ticks(duration));
            }
        }

        public static uint Ticks(float seconds) =>
            (uint)Math.Round(seconds * MatchMotion.TickRate, MidpointRounding.AwayFromZero);

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
