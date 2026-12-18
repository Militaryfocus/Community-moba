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

        public void ConfigureBrush(IReadOnlyList<Brush> zones, float revealSeconds)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up brush before the match.");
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
            if (brush.Length == 0 || hp[index] <= 0f) return true;
            var target = motion.HeroAt(index);
            return target.Spec.Team == team || revealedThrough[index] > TickIndex ||
                CanSeePoint(team, target.Position, target.Spec.BodyRadius);
        }

        internal bool CanNeutralSeeHero(int index) =>
            brush.Length == 0 || revealedThrough[index] > TickIndex || BrushAt(motion.HeroAt(index).Position) < 0;

        public bool CanSeePoint(int team, Vector2 point, float radius = 0f)
        {
            int zone = BrushAt(point);
            if (zone < 0) return true;
            for (int i = 0; i < hp.Length; i++)
            {
                var scout = motion.HeroAt(i);
                if (hp[i] > 0f && scout.Spec.Team == team && BrushAt(scout.Position) == zone) return true;
            }
            return Lanes?.StructureReveals(team, point, radius) == true;
        }

        private void RevealHero(int index)
        {
            if (brush.Length > 0) revealedThrough[index] = TickIndex + revealTicks;
        }
    }
}
