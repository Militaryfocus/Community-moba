#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        public readonly struct Brush
        {
            public readonly Vector2 Center, Radii;
            public Brush(Vector2 center, Vector2 radii)
            {
                if (!(radii.X > 0) || !(radii.Y > 0)) throw new ArgumentOutOfRangeException(nameof(radii));
                Center = center; Radii = radii;
            }

            internal bool Contains(Vector2 position) => ((position - Center) / Radii).LengthSquared() <= 1f;
        }

        private Brush[] brush = Array.Empty<Brush>();
        private uint[] revealedThrough = Array.Empty<uint>();
        private uint revealTicks;
        private float heroSight, creepSight;

        public bool UsesTeamVision => heroSight > 0f;

        public void ConfigureBrush(IReadOnlyList<Brush> zones, float revealSeconds, float heroSightRadius = 0f, float creepSightRadius = 0f)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up brush before the match.");
            if (float.IsNaN(heroSightRadius) || float.IsInfinity(heroSightRadius) || heroSightRadius < 0f ||
                float.IsNaN(creepSightRadius) || float.IsInfinity(creepSightRadius) || creepSightRadius < 0f ||
                (heroSightRadius == 0f) != (creepSightRadius == 0f))
                throw new ArgumentOutOfRangeException(nameof(heroSightRadius));
            heroSight = heroSightRadius; creepSight = creepSightRadius;
            brush = new Brush[zones.Count];
            for (int i = 0; i < zones.Count; ++i) brush[i] = zones[i];
            revealedThrough = new uint[hp.Length];
            revealTicks = (uint)MathF.Ceiling(Math.Max(0f, revealSeconds) * MatchMotion.TickRate);
            if (Neutrals != null) Neutrals.CanSeeHero = CanNeutralSeeHero;
        }

        private int BrushAt(Vector2 position)
        {
            for (int i = 0; i < brush.Length; ++i)
                if (brush[i].Contains(position)) return i;
            return -1;
        }

        public bool CanSeeHero(int team, int index)
        {
            if (hp[index] <= 0f) return true;
            var target = motion.HeroAt(index);
            if (target.Spec.Team == team) return true;
            bool revealed = revealedThrough.Length > index && revealedThrough[index] > TickIndex;
            if (!UsesTeamVision)
                return brush.Length == 0 || revealed || CanSeePoint(team, target.Position, target.Spec.BodyRadius);
            return TeamSees(team, target.Position, target.Spec.BodyRadius, revealed);
        }

        internal bool CanNeutralSeeHero(int index) =>
            brush.Length == 0 || revealedThrough[index] > TickIndex || BrushAt(motion.HeroAt(index).Position) < 0;

        public bool CanSeePoint(int team, Vector2 point, float radius = 0f)
        {
            if (UsesTeamVision) return TeamSees(team, point, radius, false);
            int zone = BrushAt(point);
            if (zone < 0) return true;
            for (int i = 0; i < hp.Length; i++)
            {
                var scout = motion.HeroAt(i);
                if (hp[i] > 0f && scout.Spec.Team == team && BrushAt(scout.Position) == zone) return true;
            }
            return Lanes?.StructureReveals(team, point, radius) == true;
        }

        // A reveal bypasses brush concealment, never distance. Each side
        // sees a target through a living ally, a living wave or a friendly structure.
        private bool TeamSees(int team, Vector2 point, float radius, bool revealed)
        {
            int zone = revealed ? -1 : BrushAt(point);
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f) continue;
                var scout = motion.HeroAt(i);
                if (scout.Spec.Team != team || (zone >= 0 && BrushAt(scout.Position) != zone)) continue;
                float reach = heroSight + Math.Max(0f, radius);
                if (Vector2.DistanceSquared(scout.Position, point) <= reach * reach) return true;
            }
            if (Lanes == null) return false;
            if (Lanes.StructureReveals(team, point, radius)) return true;
            foreach (var creep in Lanes.Creeps)
            {
                if (creep.Health <= 0f || creep.Team != team || (zone >= 0 && BrushAt(creep.Position) != zone)) continue;
                float reach = creepSight + Math.Max(0f, radius);
                if (Vector2.DistanceSquared(creep.Position, point) <= reach * reach) return true;
            }
            return false;
        }

        private void RevealHero(int index)
        {
            if (brush.Length > 0) revealedThrough[index] = TickIndex + revealTicks;
        }
    }
}
