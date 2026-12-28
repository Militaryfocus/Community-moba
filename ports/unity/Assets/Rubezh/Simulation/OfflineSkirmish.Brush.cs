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
            public readonly int Group;
            public Brush(Vector2 center, Vector2 radii,int group=0)
            {
                if (!(radii.X > 0) || !(radii.Y > 0) || float.IsInfinity(radii.X) || float.IsInfinity(radii.Y) ||
                    float.IsNaN(center.X) || float.IsNaN(center.Y) || float.IsInfinity(center.X) || float.IsInfinity(center.Y) || group<0)
                    throw new ArgumentOutOfRangeException(nameof(radii));
                Center = center; Radii = radii; Group=group;
            }

            internal bool Contains(Vector2 position) => ((position - Center) / Radii).LengthSquared() <= 1f;
        }

        public enum VisibilityState { Visible, Hidden, Concealed, Invisible, Revealed, LastKnown }
        private uint[] forcedRevealThrough = Array.Empty<uint>();
        private uint[] invisibleThrough = Array.Empty<uint>();
        private bool[] enemySawDeath = Array.Empty<bool>();
        private Brush[] brush = Array.Empty<Brush>();
        private int[] brushGroups=Array.Empty<int>();
        private uint[] revealedThrough = Array.Empty<uint>();
        private uint revealTicks, brushTransitionTicks;
        private uint[] transitionThrough = Array.Empty<uint>();
        private int[] beforeBrush = Array.Empty<int>();
        private Vector2[] beforePosition = Array.Empty<Vector2>();
        private bool[] beforeSeen = Array.Empty<bool>();
        private bool skillBrushTransitionPending;
        private float heroSight, creepSight;

        public bool UsesTeamVision => heroSight > 0f;
        public float HeroSightRadius => heroSight;
        public float CreepSightRadius => creepSight;

        public void ConfigureBrush(IReadOnlyList<Brush> zones, float revealSeconds, float heroSightRadius = 0f, float creepSightRadius = 0f, float transitionSeconds = 0f)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up brush before the match.");
            if (float.IsNaN(heroSightRadius) || float.IsInfinity(heroSightRadius) || heroSightRadius < 0f ||
                float.IsNaN(creepSightRadius) || float.IsInfinity(creepSightRadius) || creepSightRadius < 0f ||
                (heroSightRadius == 0f) != (creepSightRadius == 0f))
                throw new ArgumentOutOfRangeException(nameof(heroSightRadius));
            if(!(revealSeconds>=0f && revealSeconds<=120f))throw new ArgumentOutOfRangeException(nameof(revealSeconds));
            if (float.IsNaN(transitionSeconds) || float.IsInfinity(transitionSeconds) || transitionSeconds < 0f || transitionSeconds > 1f)
                throw new ArgumentOutOfRangeException(nameof(transitionSeconds));
            heroSight = heroSightRadius; creepSight = creepSightRadius;
            brushTransitionTicks = SkillTiming.Ticks(transitionSeconds);
            transitionThrough = new uint[hp.Length];
            beforeBrush = new int[hp.Length];
            beforePosition = new Vector2[hp.Length];
            beforeSeen = new bool[hp.Length];
            brush = new Brush[zones.Count];
            brushGroups=new int[zones.Count];
            var shared=new Dictionary<int,int>();
            for(int i=0;i<zones.Count;i++)
            {
                // Recheck default structs and preserve the original
                // independent identity when no explicit group was authored.
                var zone=zones[i];
                brush[i]=new Brush(zone.Center,zone.Radii,zone.Group);
                brushGroups[i]=i;
                if(zone.Group==0)continue;
                if(shared.TryGetValue(zone.Group,out int group))brushGroups[i]=group;
                else shared.Add(zone.Group,i);
            }
            revealedThrough = new uint[hp.Length];
            forcedRevealThrough = new uint[hp.Length];
            invisibleThrough = new uint[hp.Length];
            enemySawDeath = new bool[hp.Length];
            revealTicks = (uint)MathF.Ceiling(Math.Max(0f, revealSeconds) * MatchMotion.TickRate);
            if (Neutrals != null) Neutrals.CanSeeHero = CanNeutralSeeHero;
        }

        private int BrushAt(Vector2 position)
        {
            for (int i = 0; i < brush.Length; ++i)
                if (brush[i].Contains(position)) return brushGroups[i];
            return -1;
        }

        public bool CanSeeHero(int team, int index)
        {
            var state=HeroVisibility(team,index);
            return state is VisibilityState.Visible or VisibilityState.Revealed;
        }

        // Canonical state for live entities. A corpse is not a vision source
        // or a target and uses a separate, witnessed presentation rule.
        public VisibilityState HeroVisibility(int team,int index)
        {
            var target=motion.HeroAt(index);
            if(target.Spec.Team==team)return VisibilityState.Visible;
            if(hp[index]<=0f)return UsesTeamVision?VisibilityState.Hidden:VisibilityState.Visible;
            bool revealed=(revealedThrough.Length>index && revealedThrough[index]>TickIndex) ||
                (transitionThrough.Length>index && transitionThrough[index]>TickIndex);
            if(!UsesTeamVision)
                return brush.Length==0 || revealed || CanSeePoint(team,target.Position,target.Spec.BodyRadius) ?
                    VisibilityState.Visible : VisibilityState.Concealed;
            if(forcedRevealThrough[index]>TickIndex)return VisibilityState.Revealed;
            if(invisibleThrough[index]>TickIndex)return VisibilityState.Invisible;
            int zone=BrushAt(target.Position);
            if(TeamSees(team,target.Position,target.Spec.BodyRadius,revealed?-1:zone))
                return revealed?VisibilityState.Revealed:VisibilityState.Visible;
            return zone>=0?VisibilityState.Concealed:VisibilityState.Hidden;
        }

        // A two-team match needs one enemy-only reveal timer per hero.
        // This is a genuine detection effect, not the ordinary self reveal
        // on attacking, which still requires a friendly source in range.
        internal void RevealToTeam(int team,int index,float seconds)
        {
            if(!UsesTeamVision || seconds<=0f || team==motion.HeroAt(index).Spec.Team || hp[index]<=0f)return;
            forcedRevealThrough[index]=Math.Max(forcedRevealThrough[index],TickIndex+SkillTiming.Ticks(seconds));
        }

        internal void GrantInvisibility(int index,float seconds)
        {
            if(!UsesTeamVision || hp[index]<=0f || seconds<=0f)return;
            invisibleThrough[index]=Math.Max(invisibleThrough[index],TickIndex+SkillTiming.Ticks(seconds));
        }

        internal void CaptureDeathVisibility(int index)
        {
            if(UsesTeamVision)enemySawDeath[index]=CanSeeHero(1-motion.HeroAt(index).Spec.Team,index);
        }

        public bool CanSeeCorpse(int team,int index)
        {
            if(hp[index]>0f)return false;
            var target=motion.HeroAt(index);
            return !UsesTeamVision || target.Spec.Team==team ||
                (enemySawDeath[index] && CanSeePoint(team,target.Position,target.Spec.BodyRadius));
        }

        private void ResetVisionLife(int index)
        {
            if(revealedThrough.Length<=index)return;
            revealedThrough[index]=transitionThrough[index]=forcedRevealThrough[index]=invisibleThrough[index]=0;
            enemySawDeath[index]=false;
        }

        // The crossed eye is only a local player's factual concealment state,
        // never an estimate based on which enemy happens to be rendered.
        public bool InBrush(int index) => hp[index] > 0f && BrushAt(motion.HeroAt(index).Position) >= 0;

        public bool IsConcealedByBrush(int index) => InBrush(index) &&
            !CanSeeHero(1 - motion.HeroAt(index).Spec.Team, index);

        internal void CaptureBrushTransitions()
        {
            // A map can disable the concealment grace period while bots
            // still need the start-of-step sight sample for projectile aim.
            if (!UsesTeamVision || (brushTransitionTicks == 0 && !TracksBotMotion)) return;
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
                    if (!motion.HasVisionBlockers && invisibleThrough[i]<=TickIndex &&
                        (beforeBrush[i] < 0 || beforeBrush[i] == beforeBrush[j] ||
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
                    if (!beforeSeen[i] || Vector2.DistanceSquared(beforePosition[i], beforePosition[j]) > reach * reach ||
                        !motion.ClearSight(beforePosition[i],beforePosition[j]))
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
            (!UsesTeamVision || invisibleThrough[index]<=TickIndex) &&
            (brush.Length == 0 || revealedThrough[index] > TickIndex || BrushAt(motion.HeroAt(index).Position) < 0);

        // Position and spawn/capture announcements are public map facts;
        // combat phase, health and automatic target selection are not.
        public bool CanSeeGuardian(int team) => Guardian is { BodyPresent:true } boss &&
            (!UsesTeamVision || CanSeePoint(team,boss.Position,boss.Radius));

        public bool GuardianDangerFor(int index)
        {
            var actor=motion.HeroAt(index);
            return hp[index]>0f && CanSeeGuardian(actor.Spec.Team) &&
                Guardian is { Phase:GuardianEncounter.Stance.Windup } boss &&
                Vector2.Distance(actor.Position,boss.Position)<=boss.Balance.attack_range+2f;
        }

        private bool TryVisibleGuardianAttack(MatchMotion.HeroState actor,float range,float damage) =>
            Guardian?.CanAutoAttack(actor,range,TickIndex)==true && CanSeeGuardian(actor.Spec.Team) &&
            Guardian.ReceiveHit(this,actor,damage);

        public bool CanSeePoint(int team, Vector2 point, float radius = 0f)
        {
            if (UsesTeamVision) return TeamSees(team, point, radius, BrushAt(point));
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
        private bool RoamerSoleVisionSource(int scout,int target)
        {
            if(!UsesTeamVision||hp[scout]<=0f||hp[target]<=0f||forcedRevealThrough[target]>TickIndex||
                invisibleThrough[target]>TickIndex)return false;
            var observer=motion.HeroAt(scout);var other=motion.HeroAt(target);
            int zone=revealedThrough[target]>TickIndex||transitionThrough[target]>TickIndex?-1:BrushAt(other.Position);
            float reach=heroSight+other.Spec.BodyRadius;
            if(Vector2.DistanceSquared(observer.Position,other.Position)>reach*reach||
                (zone>=0&&BrushAt(observer.Position)!=zone)||!motion.ClearSight(observer.Position,other.Position))return false;
            return !TeamSees(observer.Spec.Team,other.Position,other.Spec.BodyRadius,zone,scout);
        }

        private bool TeamSees(int team, Vector2 point, float radius, int zone,int excluded=-1)
        {
            float extra = Math.Max(0f, radius);
            float heroReach = heroSight + extra;
            float heroReachSq = heroReach * heroReach;
            for (int i = 0; i < hp.Length; i++)
            {
                if(i==excluded||hp[i]<=0f)continue;
                var scout = motion.HeroAt(i);
                if (scout.Spec.Team != team ||
                    !(Vector2.DistanceSquared(scout.Position, point) <= heroReachSq) ||
                    (zone >= 0 && BrushAt(scout.Position) != zone) ||
                    !motion.ClearSight(scout.Position,point)) continue;
                return true;
            }
            if(KitVisionSees(team,point,radius,zone))return true;
            // Passive tower and wave sight covers open ground only. A scout
            // inside this group or an explicit reveal is required in brush.
            if (Lanes == null) return false;
            if (zone < 0 && Lanes.StructureReveals(team, point, radius,motion)) return true;
            float creepReach = creepSight + extra;
            float creepReachSq = creepReach * creepReach;
            // The live list is read synchronously; indexed iteration avoids
            // boxing its IReadOnlyList enumerator in every sight query.
            var creeps=Lanes.Creeps;
            for(int i=0;i<creeps.Count;i++)
            {
                var creep=creeps[i];
                if(creep.Health<=0f||creep.Team!=team||(creep.IsSummon&&creep.SummonSight<=0f)||
                    !(Vector2.DistanceSquared(creep.Position,point)<=(creep.IsSummon?(creep.SummonSight+extra)*(creep.SummonSight+extra):creepReachSq)) ||
                    (zone>=0 && (!creep.IsSummon || BrushAt(creep.Position)!=zone)) ||
                    !motion.ClearSight(creep.Position,point)) continue;
                return true;
            }
            return false;
        }

        private void RevealHero(int index)
        {
            if(revealedThrough.Length<=index)return;
            revealedThrough[index] = TickIndex + revealTicks;
            // Offensive actions end the current ordinary invisibility.
            // A skill that grants it applies the effect after its own cast.
            invisibleThrough[index]=0;
        }
    }
}
