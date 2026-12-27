#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        // The brush snapshot is scratch space: a dash taken by another seat
        // can replace it before Gorn acts. Preserve the observed movement once
        // after walking and before any player or bot processes a skill.
        private Vector2[] observedStep = Array.Empty<Vector2>();
        private void ObserveBotMovement()
        {
            if (!UsesTeamVision || brushTransitionTicks == 0 || Lanes?.HasThreeRoutes != true ||
                BotSkillPolicy?.map_skill_tactics != true) return;
            if (observedStep.Length != hp.Length) observedStep = new Vector2[hp.Length];
            for (int j = 0; j < hp.Length; j++)
                observedStep[j] = beforeSeen[j] && CanSeeHero(1 - motion.HeroAt(j).Spec.Team, j)
                    ? motion.HeroAt(j).Position - beforePosition[j] : Vector2.Zero;
        }

        // Only called in combat with a team-visible target. Re-evaluate the
        // geometry and status every tick; no queued cast tracks a hidden foe.
        // True also covers a deliberate wait instead of falling back to 3/1/2.
        private bool TryFrontlineCombo(int i, KitBotPolicy policy, int foe, float dist)
        {
            var state = rosterKits[i];
            var spec = state.Spec!;
            if (spec.id is not ("granit" or "ratibor" or "gorn")) return false;
            if (KitCasting(i, TickIndex)) return true;

            var actor = motion.HeroAt(i);
            var victim = motion.HeroAt(foe);
            var offset = victim.Position - actor.Position;
            var first = spec.skills[0];
            var second = spec.skills[1];
            var third = spec.skills[2];
            bool Ready(int slot) => TickIndex >= state.Ready[slot];
            bool StunnedAtImpact(KitSkill skill) =>
                TickIndex + SkillTiming.Ticks(skill.windup_sec) < blockActionUntil[foe] || HoldControl(i, foe, skill);

            if (spec.id == "granit")
            {
                // In melee, slam before committing to the longer channel.
                // During a pull, wait for the victim to enter the slam.
                if (Ready(1) && dist <= second.radius)
                {
                    if (!StunnedAtImpact(second)) TryKitCast(i, 1, offset, Vector2.Zero);
                    return true;
                }
                if (Ready(1))
                    foreach (var pull in hookPulls)
                        if (pull.Owner == i && pull.Target == foe && pull.End > TickIndex) return true;
                if (Ready(2) && dist <= third.radius && !HoldControl(i, foe, third))
                {
                    TryKitCast(i, 2, offset, Vector2.Zero);
                    return true;
                }
                if (!Ready(0) || dist > first.range) return true;
                var aim = OpenHook(i, first);
                if (aim.HasValue) TryKitCast(i, 0, aim.Value, Vector2.Zero);
                return true;
            }

            if (spec.id == "ratibor")
            {
                // Do not charge away from a marksman already under melee attack.
                if (TeamPlay && Ready(2) && TryProtectMarksman(i, third)) return true;
                // Charge into reach, use the spear during the stun, then
                // taunt when the victim can act again. Don't dive a bare tower.
                if (!StunnedAtImpact(second) && KitTaunter(foe, TickIndex) < 0)
                {
                    if (Ready(1) && TickIndex >= state.Rooted && hp[i] / MaxHealth(i) > policy.dash_min_hp_frac &&
                        dist > attacks[i].Range * policy.dash_min_range_frac && dist <= second.range + second.radius)
                    {
                        var landing = KitDashEndpoint(i, second, offset);
                        if (Vector2.Distance(landing, victim.Position) <= second.radius + victim.Spec.BodyRadius &&
                            SafeDash(actor.Spec.Team, landing) && TryKitCast(i, 1, offset, Vector2.Zero)) return true;
                    }
                    if (Ready(2) && dist <= third.radius + victim.Spec.BodyRadius &&
                        TryKitCast(i, 2, offset, Vector2.Zero)) return true;
                }
            }
            else
            {
                // Protect a wounded fighter before winding up the anvil.
                if (Ready(1) && hp[i] / MaxHealth(i) < policy.self_shield_hp_frac &&
                    dist < policy.self_shield_foe_dist && ActiveSkillShield(i) <= 0f &&
                    TryKitCast(i, 1, null, Vector2.Zero)) return true;
                if (Ready(2) && dist <= third.range + third.radius && !StunnedAtImpact(third))
                {
                    // At close range cut off the exit. At the limit of our
                    // reach, keep a moving hero inside the field rather than
                    // forcing an offset for a barrier that might not form.
                    float gap = Math.Min(third.radius, third.map_barrier_radius +
                        victim.Spec.BodyRadius + actor.Spec.BodyRadius);
                    // A closing enemy can run out of a field behind them.
                    // Only compare two observations made in team vision.
                    bool closing = observedStep.Length > foe && Vector2.Dot(observedStep[foe], offset) < 0f;
                    float place = !closing && dist + gap <= third.range ? dist + gap : dist;
                    var aim = Direction(offset, actor.Facing) * (place / third.range);
                    if (PlaceKitField(i, third, aim).Contains(victim.Position) &&
                        TryKitCast(i, 2, aim, Vector2.Zero)) return true;
                }
            }
            if (Ready(0) && dist <= first.range) TryKitCast(i, 0, offset, Vector2.Zero);
            return true;
        }

        // A ready hook is more useful from beside the back line than from
        // just outside the guard radius. Keep moving if no partner is near,
        // an intercept is in progress, or the target can be finished in melee.
        private bool GuardPartnerStep(int owner, int foe, out Vector2 move)
        {
            move = Vector2.Zero;
            if (HeroKey(owner) != "granit" || !TeamPlay) return false;
            var actor = motion.HeroAt(owner);
            int team = actor.Spec.Team;
            var state = rosterKits[owner];
            var kit = state.Spec!;
            float radius = kit.map_group_guard_radius;
            if (radius <= 0f || state.Ready[0] > TickIndex || orders[team].Task == TeamTask.Intercept ||
                hp[foe] <= MaxHealth(foe) * tactics!.dive_finish_hp_frac) return false;
            var enemy = motion.HeroAt(foe).Position;
            float gap = Vector2.Distance(actor.Position, enemy);
            if (gap <= kit.skills[1].radius || gap > kit.skills[0].range) return false;
            float nearest = tactics.tactical_group_radius;
            for (int j = 0; j < hp.Length; j++)
            {
                var ally = motion.HeroAt(j);
                if (j == owner || ally.Spec.Team != team || hp[j] <= 0f) continue;
                float distance = Vector2.Distance(ally.Position, actor.Position);
                if (distance <= radius - actor.Spec.BodyRadius) return false;
                if (distance >= nearest || PositionRole(j) is not (ArenaRole.Mid or ArenaRole.Gold) ||
                    recovering[j] || retreatUntil[j] > TickIndex || recall?.Active(j) == true ||
                    !motion.ClearSight(actor.Position, ally.Position)) continue;
                var screen = ally.Position + Direction(enemy - ally.Position, actor.Facing) *
                    (radius - 2f * actor.Spec.BodyRadius);
                if (Vector2.Distance(screen, enemy) > kit.skills[0].range ||
                    !motion.IsBodyLegal(screen, actor.Spec.BodyRadius) || !SafeDash(team, screen)) continue;
                nearest = distance;
                move = screen - actor.Position;
            }
            return move != Vector2.Zero;
        }

        private bool TryProtectMarksman(int owner, KitSkill cry)
        {
            var actor = motion.HeroAt(owner);
            int team = actor.Spec.Team;
            int gold = AllyAtRole(owner, team, ArenaRole.Gold);
            if (gold < 0 || !tactics!.team_guard_gold) return false;
            var ally = motion.HeroAt(gold);
            for (int j = 0; j < hp.Length; j++)
            {
                if (HeroKey(j) is not ("klin" or "mgla") || !VisibleFoe(team, j)) continue;
                var diver = motion.HeroAt(j);
                if (Vector2.Distance(actor.Position, diver.Position) > cry.radius + diver.Spec.BodyRadius ||
                    Vector2.Distance(ally.Position, diver.Position) > attacks[j].Range + ally.Spec.BodyRadius ||
                    HoldControl(owner, j, cry)) continue;
                return TryKitCast(owner, 2, null, Vector2.Zero);
            }
            return false;
        }

        private Vector2? OpenHook(int owner, KitSkill hook)
        {
            var actor = motion.HeroAt(owner);
            int team = actor.Spec.Team;
            int shared=SharedFoe(owner,hook.range,false,out _);
            float best = float.PositiveInfinity;
            Vector2? aim = null;
            for (int j = 0; j < hp.Length; j++)
            {
                var target = motion.HeroAt(j);
                if (hp[j] <= 0f || target.Spec.Team == team || !CanSeeHero(team, j) ||
                    TickIndex + SkillTiming.Ticks(hook.windup_sec) < blockActionUntil[j]) continue;
                var delta = target.Position - actor.Position;
                float distance = delta.Length();
                if (distance > hook.range || HoldControl(owner, j, hook)) continue;
                if (TeamPlay && !HookPartner(owner, j, hook, delta) &&
                    hp[j] > MaxHealth(j) * tactics!.dive_finish_hp_frac && !KitCasting(j, TickIndex) &&
                    !(orders[team].Task==TeamTask.Intercept && orders[team].Includes(owner) && orders[team].Foe==j)) continue;
                float score = distance + tactics!.focus_hp_weight * hp[j] / MaxHealth(j);
                if (j==shared) score-=tactics!.team_follow_weight;
                if (TeamPlay && orders[team].Task != TeamTask.Intercept &&
                    PositionRole(j) is ArenaRole.Gold or ArenaRole.Mid)
                    score -= tactics.team_peel_weight;
                if (score >= best) continue;
                // Wall wins ties, as in ResolveBoltStep. Hidden bodies can
                // still collide at impact but never bias the choice of ray.
                float entry = MapMotion.SegmentEntry(actor.Position, target.Position, target.Position,
                    hook.radius + target.Spec.BodyRadius);
                if (entry >= motion.ProjectileEntry(actor.Position, target.Position, hook.radius)) continue;
                bool blocked = false;
                for (int k = 0; k < hp.Length; k++)
                {
                    if (k == j || hp[k] <= 0f) continue;
                    var other = motion.HeroAt(k);
                    if (other.Spec.Team == team || !CanSeeHero(team, k)) continue;
                    if (MapMotion.SegmentEntry(actor.Position, target.Position, other.Position,
                        hook.radius + other.Spec.BodyRadius) < entry) { blocked = true; break; }
                }
                if (blocked) continue;
                best = score;
                aim = delta;
            }
            return aim;
        }
    }
}
