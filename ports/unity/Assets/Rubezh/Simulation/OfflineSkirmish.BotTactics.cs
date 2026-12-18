#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal enum BotIntent { Lane, Fight, Retreat, River, Camp, Guardian }

        [Serializable] internal sealed class TacticsRules
        {
            public float engage_range = 0f, retreat_hp_frac = 0f, return_hp_frac = 0f, fountain_stop_dist = 0f;
            public float objective_foe_dist = 0f, objective_min_hp_frac = 0f, approach_margin = 0f;
            public float camp_detour_dist = 0f, camp_min_hp_frac = 0f, strazh_foe_clear_dist = 0f;
            public int strazh_min_allies = 0, strazh_min_lead = 0;
            public string[] camp_roles = Array.Empty<string>();
        }

        private TacticsRules? tactics;
        private bool[] recovering = Array.Empty<bool>();
        private BotIntent[] intentions = Array.Empty<BotIntent>();
        private NeutralObjectives.Monster?[] objectiveTargets = Array.Empty<NeutralObjectives.Monster?>();

        internal void ConfigureBotTactics(TacticsRules rules)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up bot tactics before the first tick.");
            if (!(rules.engage_range > 0f && rules.retreat_hp_frac > 0f &&
                rules.return_hp_frac > rules.retreat_hp_frac && rules.return_hp_frac <= 1f && rules.fountain_stop_dist > 0f))
                throw new ArgumentException("Invalid Godot bot tactics rules.", nameof(rules));
            tactics = rules;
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
            int foe = Target(i, rules.engage_range, out float combatDistance);
            intentions[i] = BotIntent.Lane;
            objectiveTargets[i] = null;

            recovering[i] = health < (recovering[i] ? rules.return_hp_frac : rules.retreat_hp_frac);
            if (recovering[i])
            {
                intentions[i] = BotIntent.Retreat;
                float z = recallData?.FountainZ ?? economyCoreZ;
                var home = new Vector2(0, team == 0 ? -z : z);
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
                    ? Vector2.Zero : homeDelta;
            }

            if (Neutrals is { } nearby && nearby.RiverTactics is { } river && health >= river.min_hp_frac)
            {
                var spirit = nearby.Spirit is { Alive: true } live ? live : null;
                var target = spirit?.Position ?? nearby.NextSpiritPosition(TickIndex, river.approach_notice_sec);
                if (target.HasValue && IsRiverCandidate(i, team, target.Value, river))
                {
                    intentions[i] = BotIntent.River;
                    objectiveTargets[i] = spirit;
                    float stop = spirit == null ? river.rally_radius : Math.Max(.1f, attacks[i].Range + spirit.Radius - rules.approach_margin);
                    return StopNear(from, target.Value, stop);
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
                    return StopNear(from, boss.Position, Math.Max(.1f, reach));
                }

                if (health >= rules.camp_min_hp_frac && economyRoles != null &&
                    Array.IndexOf(rules.camp_roles, economyRoles[i]) >= 0 && Neutrals != null)
                {
                    NeutralObjectives.Monster? wanted = null;
                    float best = rules.camp_detour_dist * rules.camp_detour_dist;
                    foreach (var camp in Neutrals.Monsters)
                    {
                        if (!camp.Alive || camp.Phase == NeutralObjectives.CampPhase.Return) continue;
                        float d = Vector2.DistanceSquared(from, camp.Position);
                        if (d >= best) continue;
                        best = d; wanted = camp;
                    }
                    if (wanted != null)
                    {
                        intentions[i] = BotIntent.Camp;
                        objectiveTargets[i] = wanted;
                        return StopNear(from, wanted.Position, Math.Max(.1f, attacks[i].Range + wanted.Radius - rules.approach_margin));
                    }
                }
            }

            if (foe >= 0)
            {
                intentions[i] = BotIntent.Fight;
                return combatDistance <= attacks[i].Range ? Vector2.Zero : motion.HeroAt(foe).Position - from;
            }
            return Lanes?.Approach(actor) ?? Vector2.Zero;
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
            int allies = 0, foes = 0;
            for (int j = 0; j < hp.Length; j++)
            {
                if (hp[j] <= 0f) continue;
                var state = motion.HeroAt(j);
                if (state.Spec.Team == team) { allies++; continue; }
                foes++;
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
                BotIntent.Guardian => Guardian?.CanAutoAttack(hero, reach, TickIndex) == true &&
                    Guardian.ReceiveHit(this, hero, damage),
                _ => false
            };
        }
    }
}
