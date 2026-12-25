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
        private uint revealTicks, brushTransitionTicks;
        private uint[] transitionThrough = Array.Empty<uint>();
        private int[] beforeBrush = Array.Empty<int>();
        private Vector2[] beforePosition = Array.Empty<Vector2>();
        private bool[] beforeSeen = Array.Empty<bool>();
        private bool skillBrushTransitionPending;
        private float heroSight, creepSight;

        public bool UsesTeamVision => heroSight > 0f;

        public void ConfigureBrush(IReadOnlyList<Brush> zones, float revealSeconds, float heroSightRadius = 0f, float creepSightRadius = 0f, float transitionSeconds = 0f)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up brush before the match.");
            if (float.IsNaN(heroSightRadius) || float.IsInfinity(heroSightRadius) || heroSightRadius < 0f ||
                float.IsNaN(creepSightRadius) || float.IsInfinity(creepSightRadius) || creepSightRadius < 0f ||
                (heroSightRadius == 0f) != (creepSightRadius == 0f))
                throw new ArgumentOutOfRangeException(nameof(heroSightRadius));
            if (float.IsNaN(transitionSeconds) || float.IsInfinity(transitionSeconds) || transitionSeconds < 0f || transitionSeconds > 1f)
                throw new ArgumentOutOfRangeException(nameof(transitionSeconds));
            heroSight = heroSightRadius; creepSight = creepSightRadius;
            brushTransitionTicks = SkillTiming.Ticks(transitionSeconds);
            transitionThrough = new uint[hp.Length];
            beforeBrush = new int[hp.Length];
            beforePosition = new Vector2[hp.Length];
            beforeSeen = new bool[hp.Length];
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
            bool revealed = (revealedThrough.Length > index && revealedThrough[index] > TickIndex) ||
                (transitionThrough.Length > index && transitionThrough[index] > TickIndex);
            if (!UsesTeamVision)
                return brush.Length == 0 || revealed || CanSeePoint(team, target.Position, target.Spec.BodyRadius);
            return TeamSees(team, target.Position, target.Spec.BodyRadius, revealed);
        }

        // The crossed eye is only a local player's factual concealment state,
        // never an estimate based on which enemy happens to be rendered.
        public bool IsConcealedByBrush(int index) => hp[index] > 0f &&
            BrushAt(motion.HeroAt(index).Position) >= 0 &&
            !CanSeeHero(1 - motion.HeroAt(index).Spec.Team, index);

        internal void CaptureBrushTransitions()
        {
            if (!UsesTeamVision || brushTransitionTicks == 0) return;
            for (int i = 0; i < hp.Length; i++)
            {
                var h = motion.HeroAt(i);
                beforePosition[i] = h.Position;
                beforeBrush[i] = hp[i] > 0f ? BrushAt(h.Position) : -1;
                beforeSeen[i] = false;
            }
            // Only a nearby enemy hero can trigger the mutual-vision delay.
            // Avoid repeated full team sight tests when teams are far apart.
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f) continue;
                var h = motion.HeroAt(i);
                for (int j = 0; j < hp.Length; j++)
                {
                    if (hp[j] <= 0f) continue;
                    var enemy = motion.HeroAt(j);
                    if (enemy.Spec.Team == h.Spec.Team) continue;
                    float reach = heroSight + Math.Min(h.Spec.BodyRadius, enemy.Spec.BodyRadius);
                    if (Vector2.DistanceSquared(beforePosition[i], beforePosition[j]) > reach * reach) continue;
                    // A nearby enemy in open ground or the same brush is
                    // already a sufficient witness. Only concealed targets
                    // require the more expensive full-team sight query.
                    if (!motion.HasVisionBlockers && (beforeBrush[i] < 0 || beforeBrush[i] == beforeBrush[j] ||
                        revealedThrough[i] > TickIndex || transitionThrough[i] > TickIndex))
                        beforeSeen[i] = true;
                    else
                        beforeSeen[i] = CanSeeHero(1 - h.Spec.Team, i);
                    break;
                }
            }
        }

        internal void ApplyBrushTransitions()
        {
            if (!UsesTeamVision || brushTransitionTicks == 0) return;
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f) continue;
                var h = motion.HeroAt(i);
                int zone = BrushAt(h.Position);
                if (zone == beforeBrush[i]) continue;
                for (int j = 0; j < hp.Length; j++)
                {
                    if (hp[j] <= 0f || !beforeSeen[j]) continue;
                    var other = motion.HeroAt(j);
                    if (other.Spec.Team == h.Spec.Team) continue;
                    // The short delay cannot be triggered by an unobserved
                    // opponent. Both heroes had vision of each other and
                    // were within normal hero sight before crossing.
                    float reach = heroSight + Math.Min(h.Spec.BodyRadius, other.Spec.BodyRadius);
                    if (!beforeSeen[i] || Vector2.DistanceSquared(beforePosition[i], beforePosition[j]) > reach * reach)
                        continue;
                    if (zone >= 0)
                        transitionThrough[i] = Math.Max(transitionThrough[i], TickIndex + brushTransitionTicks);
                    if (beforeBrush[i] >= 0 && beforeBrush[j] == beforeBrush[i] &&
                        BrushAt(other.Position) == beforeBrush[i])
                        transitionThrough[j] = Math.Max(transitionThrough[j], TickIndex + brushTransitionTicks);
                }
            }
        }

        // Ordinary skill ticks do not move a hero. Capture a second sight
        // snapshot only immediately before the first actual skill dash.
        private void CaptureSkillBrushTransition()
        {
            if (skillBrushTransitionPending || !UsesTeamVision || brushTransitionTicks == 0) return;
            CaptureBrushTransitions();
            skillBrushTransitionPending = true;
        }

        private void ApplySkillBrushTransitions()
        {
            if (!skillBrushTransitionPending) return;
            ApplyBrushTransitions();
            skillBrushTransitionPending = false;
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
            float extra = Math.Max(0f, radius);
            float heroReach = heroSight + extra;
            float heroReachSq = heroReach * heroReach;
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0f) continue;
                var scout = motion.HeroAt(i);
                if (scout.Spec.Team != team ||
                    !(Vector2.DistanceSquared(scout.Position, point) <= heroReachSq) ||
                    (zone >= 0 && BrushAt(scout.Position) != zone) ||
                    !motion.ClearSight(scout.Position,point)) continue;
                return true;
            }
            if (Lanes == null) return false;
            if (Lanes.StructureReveals(team, point, radius,motion)) return true;
            float creepReach = creepSight + extra;
            float creepReachSq = creepReach * creepReach;
            foreach (var creep in Lanes.Creeps)
            {
                if (creep.Health <= 0f || creep.Team != team ||
                    !(Vector2.DistanceSquared(creep.Position, point) <= creepReachSq) ||
                    (zone >= 0 && BrushAt(creep.Position) != zone) ||
                    !motion.ClearSight(creep.Position,point)) continue;
                return true;
            }
            return false;
        }

        private void RevealHero(int index)
        {
            if (brush.Length > 0) revealedThrough[index] = TickIndex + revealTicks;
        }
    }
}
