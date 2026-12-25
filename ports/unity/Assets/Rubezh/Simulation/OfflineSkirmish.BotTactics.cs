#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal enum BotIntent { Lane, Fight, Retreat, River, Camp, Guardian, Siege, Opening }

        [Serializable] internal sealed class TacticsRules
        {
            public float engage_range = 0f, retreat_hp_frac = 0f, return_hp_frac = 0f, fountain_stop_dist = 0f;
            public float objective_foe_dist = 0f, objective_min_hp_frac = 0f, approach_margin = 0f;
            public float lane_x = 0f, lane_join_dist = 0f, lane_width = 0f, lair_margin = 0f;
            public float off_lane_penalty = 0f, tower_range = 0f, tower_low_hp_frac = 0f, defend_dist = 0f;
            public float opening_staging_z = 0f, unity_opening_engage_range = 0f;
            public float focus_hp_weight = 0f, focus_reach_bonus = 0f, dive_finish_hp_frac = 0f;
            public float camp_detour_dist = 0f, camp_min_hp_frac = 0f, strazh_foe_clear_dist = 0f;
            public int strazh_min_allies = 0, strazh_min_lead = 0;
            public string[] camp_roles = Array.Empty<string>();
        }

        private TacticsRules? tactics;
        private bool portLaneCare, portDefenseFocus, portWaveSiege, releaseEarlyRiverRally;
        private float tacticalEngageRange;
        private ArenaRole[] mapRoles = Array.Empty<ArenaRole>();
        private uint roleOpeningTicks, roamMidTicks;
        private float roamFollow;

        public void ConfigureMapRoles(float openingSeconds, float roamMidSeconds, float roamFollowDistance)
        {
            if (TickIndex != 0 || Lanes?.HasThreeRoutes != true || economyRoles == null)
                throw new InvalidOperationException("Set up three-lane roles after economy and before the first tick.");
            if (!(openingSeconds > 0f) || !(roamMidSeconds > 0f) || roamMidSeconds > openingSeconds ||
                !(roamFollowDistance > 0f) || float.IsInfinity(openingSeconds) || float.IsInfinity(roamFollowDistance))
                throw new ArgumentException("Invalid role opening parameters.");
            var assigned = new ArenaRole[hp.Length];
            var seen = new bool[2, 5];
            for (int i = 0; i < assigned.Length; i++)
            {
                var team = motion.HeroAt(i).Spec.Team;
                var role = ArenaRoles.ForClass(economyRoles[i]);
                if (seen[team, (int)role]) throw new ArgumentException("Duplicate role on a team.");
                seen[team, (int)role] = true;
                assigned[i] = role;
            }
            mapRoles = assigned;
            for(int i=0;i<assigned.Length;i++)Economy!.AssignMapRole(i,assigned[i]);
            ConfigureRoleIncome();
            roleOpeningTicks = SecondsToTicks(openingSeconds);
            roamMidTicks = SecondsToTicks(roamMidSeconds);
            roamFollow = roamFollowDistance;
        }

        public ArenaRole? PositionRole(int index) => mapRoles.Length > index && index >= 0 ? mapRoles[index] : null;

        private int AllyAtRole(int index, int team, ArenaRole role)
        {
            for (int j = 0; j < mapRoles.Length; j++)
                if (j != index && mapRoles[j] == role && hp[j] > 0f && motion.HeroAt(j).Spec.Team == team)
                    return j;
            return -1;
        }

        // A camp location is map knowledge. Its actual position, existence
        // and return phase are not known until the team has vision.
        internal bool TryKnownCamp(int team, NeutralObjectives.Monster camp, out Vector2 position,
            out NeutralObjectives.Monster? target)
        {
            target = null;
            position = camp.Home;
            if(TickIndex<camp.InitialSpawnAt)return true; // public initial timer, not hidden respawn knowledge
            if (!UsesTeamVision || (camp.Alive && CanSeePoint(team, camp.Position, camp.Radius)))
            {
                if (!camp.Alive || camp.Phase == NeutralObjectives.CampPhase.Return) return false;
                position = camp.Position;
                target = camp;
                return true;
            }
            // At a living camp's stationary home we already tested the exact
            // same sight point. Hidden state remains unknown.
            if (camp.Alive && camp.Position == camp.Home) return true;
            // An observed empty home is not a farming target. An unseen home
            // may be scouted regardless of the camp's actual hidden state.
            return !CanSeePoint(team, camp.Home, camp.Radius);
        }

        private (Vector2 Position, float Radius, NeutralObjectives.Monster? Target)? OwnJungleCamp(int team, Vector2 from)
        {
            if (Neutrals == null) return null;
            (Vector2 Position, float Radius, NeutralObjectives.Monster? Target)? nearest = null;
            float best = float.PositiveInfinity;
            foreach (var camp in Neutrals.Monsters)
            {
                if (Vector2.Dot(camp.Home, recallData?.Fountain(team) ?? EconomyCore(team)) <= 0f ||
                    !TryKnownCamp(team, camp, out var position, out var target)) continue;
                float distance = Vector2.DistanceSquared(from, position);
                if (distance >= best) continue;
                nearest = (position, camp.Radius, target); best = distance;
            }
            return nearest;
        }
        private bool[] openingReleased = Array.Empty<bool>();
        private int[] siegeTargets = Array.Empty<int>();
        private bool[] recovering = Array.Empty<bool>();
        private BotIntent[] intentions = Array.Empty<BotIntent>();
        private NeutralObjectives.Monster?[] objectiveTargets = Array.Empty<NeutralObjectives.Monster?>();

        internal void ConfigureBotTactics(TacticsRules rules, bool laneCare = false, bool defenseFocus = false, bool waveSiege = false, bool keepMovingBeforeRiverSpawn = false, bool firstWaveOpening = false)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up bot tactics before the first tick.");
            if (!(rules.engage_range > 0f && rules.retreat_hp_frac > 0f &&
                rules.return_hp_frac > rules.retreat_hp_frac && rules.return_hp_frac <= 1f && rules.fountain_stop_dist > 0f))
                throw new ArgumentException("Invalid Godot bot tactics rules.", nameof(rules));
            tactics = rules;
            portLaneCare = laneCare && rules.lane_x > 0f && rules.tower_range > 0f;
            portDefenseFocus = defenseFocus && rules.defend_dist > 0f;
            portWaveSiege = waveSiege && portLaneCare;
            releaseEarlyRiverRally = keepMovingBeforeRiverSpawn;
            openingReleased = firstWaveOpening && portLaneCare && rules.opening_staging_z > 0f && Lanes != null
                ? new bool[hp.Length] : Array.Empty<bool>();
            // Keep the original Godot profile and older bench profiles untouched.
            tacticalEngageRange = openingReleased.Length > 0 && rules.unity_opening_engage_range > 0f
                ? rules.unity_opening_engage_range : rules.engage_range;
            siegeTargets = new int[hp.Length];
            recovering = new bool[hp.Length];
            intentions = new BotIntent[hp.Length];
            objectiveTargets = new NeutralObjectives.Monster?[hp.Length];
        }

        internal BotIntent Intent(int index) => intentions.Length > index ? intentions[index] : BotIntent.Lane;
        private bool UsesTactics(int i) => tactics != null && (BotScrimmage || i != humanIndex);

        private Vector2 TacticalMove(int i)
        {
            var rules = tactics!;
            var actor = motion.HeroAt(i);
            int team = actor.Spec.Team;
            var from = actor.Position;
            float health = hp[i] / MaxHealth(i);
            int foe = Target(i, tacticalEngageRange, out float combatDistance);
            if (portDefenseFocus)
                foe = DefensiveFocus(i, actor, rules, out combatDistance);
            intentions[i] = BotIntent.Lane;
            objectiveTargets[i] = null;

            recovering[i] = health < (recovering[i] ? rules.return_hp_frac : rules.retreat_hp_frac);
            if (recovering[i])
            {
                intentions[i] = BotIntent.Retreat;
                var home = recallData?.Fountain(team) ?? EconomyCore(team);
                var homeDelta = home - from;
                if (recall != null && recallData is { enabled: true } recallRules &&
                    recallRules.bot_clearance > 0f && recallRules.bot_min_fountain_distance > 0f)
                {
                    bool safe = Target(i, recallRules.bot_clearance, out _) < 0;
                    bool tooFar = homeDelta.LengthSquared() >
                        recallRules.bot_min_fountain_distance * recallRules.bot_min_fountain_distance;
                    recall.Input(i, TickIndex + 1, safe && tooFar, !safe || RecallBlocked(i, TickIndex + 1), AtFountain(i));
                    if (recall.Active(i)) return Vector2.Zero;
                }
                return homeDelta.LengthSquared() <= rules.fountain_stop_dist * rules.fountain_stop_dist
                    ? Vector2.Zero : AvoidLair(team, from, homeDelta, rules);
            }

            var positionRole = PositionRole(i);
            bool openingRole = positionRole.HasValue && TickIndex < roleOpeningTicks;
            if (openingRole && positionRole == ArenaRole.Jungle && foe < 0 && health >= rules.camp_min_hp_frac &&
                OwnJungleCamp(team, from) is { } ownCamp)
            {
                intentions[i] = BotIntent.Camp;
                objectiveTargets[i] = ownCamp.Target;
                return SafeApproach(actor, StopNear(from, ownCamp.Position,
                    ownCamp.Target == null ? .25f : Math.Max(.1f, attacks[i].Range + ownCamp.Radius - rules.approach_margin)), rules);
            }
            if (openingRole && positionRole == ArenaRole.Roam && foe < 0)
            {
                var escortRole = TickIndex < roamMidTicks ? ArenaRole.Mid : ArenaRole.Gold;
                int ally = AllyAtRole(i, team, escortRole);
                if (ally >= 0)
                {
                    intentions[i] = BotIntent.Opening;
                    return SafeApproach(actor, StopNear(from, motion.HeroAt(ally).Position, roamFollow), rules);
                }
            }

            float lane = Lanes is { HasThreeRoutes: true }
                ? positionRole.HasValue ? Lanes.PositionRoleRoute(positionRole.Value) : Lanes.AssignedRoute(actor.Spec.Slot)
                : AssignedLane(actor, rules);
            if (openingReleased.Length > i && !openingReleased[i])
            {
                if (Lanes!.BotWaitForFirstWave(team, lane, rules.opening_staging_z, TickIndex))
                {
                    intentions[i] = BotIntent.Opening;
                    if (foe >= 0 && combatDistance <= attacks[i].Range) return Vector2.Zero;
                    return Lanes.HasThreeRoutes ? SafeApproach(actor, Lanes.RouteApproach(team,from,lane,true),rules) : OpeningRoute(actor, lane, rules);
                }
                openingReleased[i] = true;
            }

            if ((!openingRole || positionRole == ArenaRole.Jungle || positionRole == ArenaRole.Roam) &&
                Neutrals is { } nearby && nearby.RiverTactics is { } river && health >= river.min_hp_frac)
            {
                var spirit = nearby.Spirit is { Alive: true } live &&
                    (!UsesTeamVision || CanSeePoint(team, live.Position, live.Radius)) ? live : null;
                var target = spirit?.Position ?? nearby.NextSpiritPosition(TickIndex, river.approach_notice_sec);
                if (target.HasValue && IsRiverCandidate(i, team, target.Value, river) &&
                    (!releaseEarlyRiverRally || spirit != null ||
                        Vector2.DistanceSquared(from, target.Value) > river.rally_radius * river.rally_radius))
                {
                    intentions[i] = BotIntent.River;
                    objectiveTargets[i] = spirit;
                    float stop = spirit == null ? river.rally_radius : Math.Max(.1f, attacks[i].Range + spirit.Radius - rules.approach_margin);
                    return SafeApproach(actor, StopNear(from, target.Value, stop), rules);
                }
            }

            if (foe < 0 && combatDistance >= rules.objective_foe_dist)
            {
                if (Guardian is { Alive: true } boss && health >= rules.objective_min_hp_frac &&
                    CanContestGuardian(team, boss.Position, rules))
                {
                    intentions[i] = BotIntent.Guardian;
                    float reach = Math.Min(boss.Balance.attack_range + actor.Spec.BodyRadius,
                        attacks[i].Range + boss.Radius) - rules.approach_margin;
                    return SafeApproach(actor, StopNear(from, boss.Position, Math.Max(.1f, reach)), rules, ignoreLair: true);
                }

                if (health >= rules.camp_min_hp_frac && economyRoles != null && Neutrals != null &&
                    (positionRole.HasValue ? positionRole == ArenaRole.Jungle :
                        Array.IndexOf(rules.camp_roles, economyRoles[i]) >= 0))
                {
                    (Vector2 Position, float Radius, NeutralObjectives.Monster? Target)? wanted = null;
                    float best = rules.camp_detour_dist * rules.camp_detour_dist;
                    foreach (var camp in Neutrals.Monsters)
                    {
                        if (!TryKnownCamp(team, camp, out var position, out var target)) continue;
                        float d = Vector2.DistanceSquared(from, position);
                        if (d >= best) continue;
                        best = d; wanted = (position, camp.Radius, target);
                    }
                    if (wanted is { } known)
                    {
                        intentions[i] = BotIntent.Camp;
                        objectiveTargets[i] = known.Target;
                        return SafeApproach(actor, StopNear(from, known.Position, known.Target == null ? .25f : Math.Max(.1f, attacks[i].Range + known.Radius - rules.approach_margin)), rules);
                    }
                }
            }

            if (portWaveSiege && Lanes != null && health >= rules.objective_min_hp_frac &&
                (foe < 0 || (combatDistance > attacks[i].Range &&
                    !Lanes.BotNearThreatenedTower(team, from, motion.HeroAt(foe).Position, rules.defend_dist, rules.tower_range))) &&
                Lanes.TryBotWaveSiege(team, from, lane, rules.tower_range, rules.lane_join_dist, out int siege))
            {
                intentions[i] = BotIntent.Siege;
                siegeTargets[i] = siege;
                var target = Lanes.Objectives.BuildingAt(siege);
                float reach = Math.Max(.1f, attacks[i].Range + Lanes.KitBuildingRadius(siege) - rules.approach_margin);
                return SafeApproach(actor, StopNear(from, target.Position, reach), rules);
            }

            if (foe >= 0)
            {
                var enemy = motion.HeroAt(foe);
                bool unsafeDive = portLaneCare && Lanes != null &&
                    hp[foe] / MaxHealth(foe) > rules.dive_finish_hp_frac &&
                    Lanes.BotUnderUncoveredTower(team, enemy.Position, rules.tower_range, rules.tower_low_hp_frac);
                if (!unsafeDive)
                {
                    intentions[i] = BotIntent.Fight;
                    var toward = combatDistance <= attacks[i].Range ? Vector2.Zero : enemy.Position - from;
                    return SafeApproach(actor, toward, rules);
                }
            }

            if (Lanes == null) return Vector2.Zero;
            if (!portLaneCare) return Lanes.Approach(actor);
            if (!Lanes.TryBotSiegeGoal(team, from, lane, rules.off_lane_penalty, out var goal, out float radius))
                return Vector2.Zero;
            var push = StopNear(from, goal, Math.Max(.1f, attacks[i].Range + radius - rules.approach_margin));
            if (Lanes.HasThreeRoutes && Vector2.DistanceSquared(from,goal) > (rules.tower_range+1f)*(rules.tower_range+1f))
                return SafeApproach(actor, Lanes.RouteApproach(team,from,lane,false),rules);
            return SafeApproach(actor, Lanes.HasThreeRoutes ? push : JoinLane(from, goal, push, lane, rules.lane_join_dist, rules.lane_width), rules);
        }

        private static float AssignedLane(MatchMotion.HeroState actor, TacticsRules rules) =>
            actor.Spec.Slot < 0f ? -rules.lane_x : actor.Spec.Slot > 0f ? rules.lane_x :
                actor.Spec.Id % 2 == 0 ? rules.lane_x : -rules.lane_x;

        private Vector2 OpeningRoute(MatchMotion.HeroState actor, float lane, TacticsRules rules)
        {
            var from = actor.Position;
            float side = actor.Spec.Team == 0 ? -1f : 1f;
            float turnAt = rules.opening_staging_z + rules.lane_join_dist * .5f;
            // Bypass the friendly towers from the outside, then join behind the lane's wave.
            float corridor = lane + Math.Sign(lane) * (2f * rules.lane_width + actor.Spec.BodyRadius);
            var goal = side * from.Y > turnAt ? new Vector2(corridor, side * (turnAt - rules.lane_width)) :
                new Vector2(lane, side * rules.opening_staging_z);
            return SafeApproach(actor, StopNear(from, goal, rules.approach_margin), rules);
        }

        internal static Vector2 JoinLane(Vector2 from, Vector2 goal, Vector2 push, float lane, float joinDistance, float width)
        {
            if (push.LengthSquared() < .000001f || Math.Abs(goal.Y - from.Y) <= joinDistance ||
                Math.Abs(from.X - lane) <= width) return push;
            return new Vector2(lane - from.X, Math.Sign(goal.Y - from.Y) * 2f);
        }

        private Vector2 SafeApproach(MatchMotion.HeroState actor, Vector2 movement, TacticsRules rules, bool ignoreLair = false)
        {
            if (!portLaneCare) return movement;
            if (Lanes != null) movement = Lanes.BotRespectTowers(actor.Spec.Team, actor.Position, movement,
                rules.tower_range, rules.tower_low_hp_frac);
            return ignoreLair ? movement : AvoidLair(actor.Spec.Team, actor.Position, movement, rules);
        }

        private Vector2 AvoidLair(int team, Vector2 from, Vector2 movement, TacticsRules rules)
        {
            if (!portLaneCare || Guardian is not { Alive: true } boss ||
                !CanSeeGuardian(team) || movement.LengthSquared() < .000001f) return movement;
            float lair = boss.LairRadius + rules.lair_margin;
            var off = from - boss.Position;
            float distance = off.Length();
            if (distance > lair + 1f) return movement;
            var radial = distance > .01f ? off / distance : Vector2.UnitX;
            if (Vector2.Dot(movement, radial) >= 0f) return movement;
            var tangent = new Vector2(-radial.Y, radial.X);
            if (Vector2.Dot(tangent, movement) < 0f) tangent = -tangent;
            return tangent + radial * Math.Clamp((lair - distance) / lair, 0f, 1f);
        }

        private int DefensiveFocus(int index, MatchMotion.HeroState actor, TacticsRules rules, out float edge)
        {
            int found = -1;
            edge = float.PositiveInfinity;
            float best = float.PositiveInfinity;
            int team = actor.Spec.Team;
            for (int j = 0; j < hp.Length; j++)
            {
                if (hp[j] <= 0f) continue;
                var enemy = motion.HeroAt(j);
                if (enemy.Spec.Team == team || !CanSeeHero(team, j)) continue;
                float distance = Vector2.Distance(actor.Position, enemy.Position);
                if (distance >= tacticalEngageRange && (distance >= rules.defend_dist || Lanes == null ||
                    !Lanes.BotNearThreatenedTower(team, actor.Position, enemy.Position, rules.defend_dist, rules.tower_range))) continue;
                float score = distance + rules.focus_hp_weight * hp[j] / MaxHealth(j);
                if (distance <= attacks[index].Range + 1f) score -= rules.focus_reach_bonus;
                if (score >= best - .0001f) continue;
                best = score;
                found = j;
                edge = Math.Max(0f, distance - enemy.Spec.BodyRadius);
            }
            return found;
        }

        private bool IsRiverCandidate(int i, int team, Vector2 target, NeutralObjectives.RiverBot rules)
        {
            float ownDist = Vector2.DistanceSquared(motion.HeroAt(i).Position, target);
            if (ownDist > rules.join_radius * rules.join_radius || rules.join_limit <= 0) return false;
            int ahead = 0;
            for (int j = 0; j < hp.Length; j++)
            {
                if (j == i || !UsesTactics(j) || hp[j] <= 0f || motion.HeroAt(j).Spec.Team != team ||
                    hp[j] / MaxHealth(j) < Math.Max(rules.min_hp_frac, recovering[j] ? tactics!.return_hp_frac : tactics!.retreat_hp_frac)) continue;
                float d = Vector2.DistanceSquared(motion.HeroAt(j).Position, target);
                if (d < ownDist || (d == ownDist && j < i)) ahead++;
            }
            return ahead < rules.join_limit;
        }

        private bool CanContestGuardian(int team, Vector2 at, TacticsRules rules)
        {
            int allies=PublicAliveCount(team),foes=PublicAliveCount(1-team);
            for (int j = 0; j < hp.Length; j++)
            {
                if (hp[j] <= 0f) continue;
                var state = motion.HeroAt(j);
                if (state.Spec.Team == team) continue;
                if (CanSeeHero(team, j) && Vector2.DistanceSquared(state.Position, at) <
                    rules.strazh_foe_clear_dist * rules.strazh_foe_clear_dist) return false;
            }
            return allies >= rules.strazh_min_allies && allies - foes >= rules.strazh_min_lead;
        }

        private static Vector2 StopNear(Vector2 from, Vector2 at, float stop)
        {
            Vector2 v = at - from;
            return v.LengthSquared() <= stop * stop ? Vector2.Zero : v;
        }

        private bool TryTacticalAttack(int index, MatchMotion.HeroState hero, float reach, float damage)
        {
            return Intent(index) switch
            {
                BotIntent.River or BotIntent.Camp => objectiveTargets[index] is { } target &&
                    Neutrals?.TryAttackObjective(this, hero, target, reach, damage) == true,
                BotIntent.Siege => Lanes?.TryBotWaveHit(hero, siegeTargets[index], reach, damage, TickIndex, tactics!.tower_range,index,this) == true,
                BotIntent.Guardian => TryVisibleGuardianAttack(hero,reach,damage),
                _ => false
            };
        }
    }
}
