using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Geometry and lifetime shared by the standalone parity runner and the Unity fight.
    public static class BoltMotion
    {
        public readonly struct Config
        {
            public readonly float Range, Speed, Radius, Damage, SpawnOffset, Cooldown;

            public Config(float range, float speed, float radius, float damage, float spawnOffset, float cooldown)
            {
                if (!Positive(range) || !Positive(speed) || !Positive(radius) || !Positive(damage) ||
                    !Positive(cooldown) || float.IsNaN(spawnOffset) || float.IsInfinity(spawnOffset) || spawnOffset < 0f)
                    throw new ArgumentOutOfRangeException(nameof(range), "Invalid projectile data.");
                Range = range;
                Speed = Math.Max(1f, speed);
                Radius = radius;
                Damage = damage;
                SpawnOffset = spawnOffset;
                Cooldown = cooldown;
            }
        }

        public readonly struct State
        {
            public readonly Vector2 Position, Direction;
            public readonly double Life;
            public State(Vector2 position, Vector2 direction, double life)
            {
                Position = position;
                Direction = direction;
                Life = life;
            }
        }

        private const double dt = 1.0 / MatchMotion.TickRate;

        public static State Launch(Vector2 origin, float facing, Vector2 aim, Config cfg)
        {
            var limit = Math.Max(Math.Abs(aim.X), Math.Abs(aim.Y));
            if (float.IsInfinity(limit) || float.IsNaN(limit) || aim.LengthSquared() < .000001f)
                aim = new Vector2(MathF.Cos(facing), MathF.Sin(facing));
            else
                aim = Vector2.Normalize(aim / limit);
            return new State(origin + aim * cfg.SpawnOffset, aim, (double)cfg.Range / cfg.Speed);
        }

        public static State Advance(State state, Config cfg) =>
            new State(state.Position + state.Direction * cfg.Speed * (float)dt, state.Direction, state.Life - dt);

        public static bool Touches(State state, Config cfg, Vector2 center, float radius) =>
            Vector2.Distance(state.Position, center) <= cfg.Radius + radius;

        // A terrain-sensitive shot uses swept contact order, including the
        // exact fraction before a wall. Legacy/pass-through bolts keep their
        // established endpoint collision behaviour.
        internal static float ImpactScore(State state,Config cfg,Vector2 center,float radius,
            Vector2? segmentStart=null,float wallEntry=float.PositiveInfinity)
        {
            if(!segmentStart.HasValue)
                return Touches(state,cfg,center,radius)?Vector2.Distance(state.Position,center):float.PositiveInfinity;
            float hit=MapMotion.SegmentEntry(segmentStart.Value,state.Position,center,cfg.Radius+radius);
            return hit<wallEntry?hit:float.PositiveInfinity;
        }

        private static bool Positive(float value) => value > 0f && !float.IsInfinity(value);
    }
}
