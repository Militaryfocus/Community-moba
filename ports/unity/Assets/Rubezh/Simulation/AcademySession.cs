#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Headless lesson driver. No network, bots, economy or persistent rewards.
    // Balance fields come from training.json and hero_iskra.json; lesson geometry
    // follows the Godot lessons.tres (three-metre offset, 0.85 m acceptance).
    internal sealed class AcademySession
    {
        internal enum Lesson { Move, Attack, Bolt, Summary }
        internal enum Outcome { Pending, Completed, Skipped }
        internal enum Impact { None, Attack, Bolt }

        [Serializable]
        internal sealed class Layout
        {
            public float start_x = 0f, start_z = -10f, target_offset = 2.2f;
            public float patrol_half_width = 2.4f, patrol_input = .45f;
            public int stuck_ticks = 6;
        }

        private readonly Layout layout;
        private readonly MatchMotion.HeroSpec spec;
        private readonly OfflineSkirmish.BasicAttack attack;
        private readonly BoltMotion.Config bolt;
        private readonly IReadOnlyList<MapMotion.Circle> obstacles;
        private readonly Vector2 extent;
        private readonly float margin;
        private readonly Vector2 spawn, fixedDummy;
        private readonly Outcome[] results = new Outcome[3];
        private const float StepSeconds = 1f / MatchMotion.TickRate;
        private const float MarkerRadius = .85f;
        private BoltMotion.State? projectile;
        private uint attackReady, boltReady;
        private Vector2 patrolOrigin;
        private int patrolDirection, stuck;
        private float facing;

        internal Lesson Current { get; private set; }
        internal uint Tick { get; private set; }
        internal Vector2 Position { get; private set; }
        internal Vector2 Dummy { get; private set; }
        internal Vector2 Marker => spawn + new Vector2(3f, 0f);
        internal Vector2? Projectile => projectile?.Position;
        internal uint LastHitTick { get; private set; }
        internal float LastDamage { get; private set; }
        internal Impact LastImpact { get; private set; }
        internal Outcome Result(Lesson lesson) => results[(int)lesson];

        internal AcademySession(Layout layout, MatchMotion.HeroSpec spec, OfflineSkirmish.BasicAttack attack,
            BoltMotion.Config bolt, IReadOnlyList<MapMotion.Circle> obstacles, Vector2 extent, float margin)
        {
            this.layout = layout;
            this.spec = spec;
            this.attack = attack;
            this.bolt = bolt;
            this.obstacles = obstacles;
            this.extent = extent;
            this.margin = margin;
            spawn = Move(new Vector2(layout.start_x, layout.start_z), Vector2.Zero);
            fixedDummy = Move(spawn, Vector2.UnitY * layout.target_offset);
            Repeat();
        }

        private Vector2 Move(Vector2 from, Vector2 delta) =>
            MapMotion.Move(from, delta, spec.BodyRadius, obstacles, extent, margin);

        internal void Repeat()
        {
            if (Current == Lesson.Summary)
            {
                Array.Clear(results, 0, results.Length);
                Current = Lesson.Move;
            }
            if (Current == Lesson.Move)
            {
                Position = spawn;
                facing = MathF.PI * .5f;
            }
            PrepareAttempt();
        }

        private void PrepareAttempt()
        {
            projectile = null;
            attackReady = boltReady = Tick;
            LastHitTick = 0;
            LastDamage = 0f;
            LastImpact = Impact.None;
            Dummy = Current == Lesson.Bolt ? Move(Position, Vector2.UnitY * layout.target_offset) : fixedDummy;
            patrolOrigin = Dummy;
            patrolDirection = 1;
            stuck = 0;
        }

        internal bool Skip() => Finish(Outcome.Skipped);

        private bool Finish(Outcome result)
        {
            if (Current == Lesson.Summary) return false;
            results[(int)Current] = result;
            Current++;
            // Preserve the last confirmed hit for presentation on the transition tick.
            if (Current == Lesson.Bolt)
            {
                Dummy = Move(Position, Vector2.UnitY * layout.target_offset);
                patrolOrigin = Dummy;
                patrolDirection = 1;
                stuck = 0;
            }
            projectile = null;
            attackReady = boltReady = Tick;
            return true;
        }

        internal void Advance(Vector2 move, bool basic, Vector2? boltAim)
        {
            if (Current == Lesson.Summary) return;
            Tick++;
            float length = move.Length();
            if (!(length > 0) || float.IsInfinity(length)) move = Vector2.Zero;
            else if (length > 1f) move /= length;
            if (move != Vector2.Zero) facing = MathF.Atan2(move.Y, move.X);
            Position = Move(Position, move * (spec.MoveSpeed * StepSeconds));
            if (Current == Lesson.Move)
            {
                if (Vector2.DistanceSquared(Position, Marker) <= MarkerRadius * MarkerRadius)
                    Finish(Outcome.Completed);
                return;
            }
            if (Current == Lesson.Attack)
            {
                if (basic && Tick >= attackReady &&
                    Vector2.Distance(Position, Dummy) - spec.BodyRadius <= attack.Range)
                {
                    attackReady = Tick + SkillTiming.Ticks(attack.Cooldown);
                    Hit(Impact.Attack, attack.Damage);
                }
                return;
            }

            var x = Dummy.X - patrolOrigin.X;
            if (x > layout.patrol_half_width) patrolDirection = -1;
            else if (x < -layout.patrol_half_width) patrolDirection = 1;
            var next = Move(Dummy, Vector2.UnitX * (patrolDirection * layout.patrol_input * spec.MoveSpeed * StepSeconds));
            stuck = MathF.Abs(next.X - Dummy.X) < .001f ? stuck + 1 : 0;
            if (stuck >= Math.Max(1, layout.stuck_ticks)) { patrolDirection = -patrolDirection; stuck = 0; }
            Dummy = next;
            if (boltAim.HasValue && Tick >= boltReady && projectile == null)
            {
                projectile = BoltMotion.Launch(Position, facing, boltAim.Value, bolt);
                boltReady = Tick + SkillTiming.Ticks(bolt.Cooldown);
            }
            if (projectile is BoltMotion.State shot)
            {
                shot = BoltMotion.Advance(shot, bolt);
                if (BoltMotion.Touches(shot, bolt, Dummy, spec.BodyRadius))
                    Hit(Impact.Bolt, bolt.Damage);
                else projectile = shot.Life > 0 ? shot : null;
            }
        }

        private void Hit(Impact kind, float amount)
        {
            if (!(amount > 0)) return;
            LastImpact = kind;
            LastHitTick = Tick;
            LastDamage = amount;
            Finish(Outcome.Completed);
        }
    }
}
