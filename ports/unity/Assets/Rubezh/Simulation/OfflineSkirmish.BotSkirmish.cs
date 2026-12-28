#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        // Called only during a visible three-lane fight. Make one decision
        // per tick: a dead or concealed target cannot be followed by index.
        private bool TrySkirmishCombo(int i, KitBotPolicy policy, int foe, float dist)
        {
            var state = rosterKits[i];
            var kit = state.Spec!;
            var actor = motion.HeroAt(i);
            var target = motion.HeroAt(foe);
            Vector2 offset = target.Position - actor.Position;
            var skills = kit.skills;
            bool Ready(int slot) => SkillUnlocked(i, slot + 1) && CanFundSkill(i,slot+1) && TickIndex >= state.Ready[slot];
            bool Cast(int slot, Vector2 aim) => skills[slot].kind == "projectile"
                ? CastBotProjectile(i, slot, foe, aim) : TryKitCast(i, slot, aim, Vector2.Zero);
            bool Field(int slot, bool chooseOpener = false)
            {
                var s = skills[slot];
                if (!Ready(slot) || dist > s.range + s.radius || HoldControl(i, foe, s)) return false;
                // Change only a legal two-cast sequence. The next cast still
                // reacquires a visible foe, checks range and pays its own cost.
                if (chooseOpener && HasCombatModel(i) && Ready(0) && dist <= skills[0].range &&
                    ResourceAmount(i) >= ReserveCost(i, 0) + ReserveCost(i, slot) &&
                    !HoldControl(i, foe, skills[0]))
                {
                    float control = TickIndex < blockActionUntil[foe] || TickIndex < rosterKits[foe].Rooted
                        ? 1f : TickIndex < rosterKits[foe].Slowed ? 0f : -1f;
                    if (LearnedCombat(i, 0, control, 2f * hp[foe] / MaxHealth(foe) - 1f) > .1f && Cast(0, offset))
                    {
                        RecordCombatChoice(i, 0);
                        return true;
                    }
                }
                return Cast(slot, ClusterAim(i, foe, s));
            }

            if (TeamPlay && (kit.id is "strizh" or "veya") && Ready(1) && TickIndex >= state.Rooted &&
                InHostileVolley(i) && dist > 0f)
            {
                // Step out across the edge of a visible barrage, with a
                // straight escape as fallback when the flank is blocked.
                var side = new Vector2(-offset.Y, offset.X);
                bool Evade(Vector2 away)
                {
                    var aim = Vector2.Normalize(away) * dist;
                    return CanKite(i, 1, skills[1], aim) && Cast(1, aim);
                }
                if (Evade(side - offset) || Evade(-side - offset) || Evade(-offset)) return true;
            }
            switch (kit.id)
            {
                case "veya":
                    // Keep the five-shot cadence by sidestepping a close pursuer.
                    // Aim the rain after the dart rather than leading with the area.
                    if (Ready(1) && dist>0f && dist<attacks[i].Range*policy.kite_range_frac &&
                        TickIndex>=state.Rooted && CanKite(i,1,skills[1],-offset) && Cast(1,-offset)) return true;
                    if (Ready(0) && dist<=skills[0].range && Cast(0,offset)) return true;
                    bool locked = TickIndex < rosterKits[foe].Rooted || TickIndex < blockActionUntil[foe];
                    if (Ready(2) && (locked || TickIndex < rosterKits[foe].Slowed || dist <= attacks[i].Range) &&
                        (locked || VeyaVolleyWindow(i, foe, dist, offset, skills[2]))) Field(2);
                    return true;
                case "klin":
                    // Save the finisher for a wound, inspect each landing independently.
                    // Never chain a second dash into a target that was lost in fog.
                    if (Ready(2) && dist<=skills[2].range && hp[foe]<=MaxHealth(foe)*.38f && Cast(2,offset))
                        return true;
                    if (TickIndex<state.Rooted || hp[i]<=MaxHealth(i)*policy.dash_min_hp_frac) return true;
                    for (int step=0;step<2;step++)
                    {
                        var blade=skills[step];
                        if (!Ready(step) || dist>blade.range+blade.radius || dist<.1f) continue;
                        if (step == 1 && TeamPlay && ReservePhase(i, foe)) break;
                        var direction=DashAim(blade,offset);
                        var landing=KitDashEndpoint(i,blade,direction);
                        if (Vector2.Distance(landing,target.Position)<=blade.radius+target.Spec.BodyRadius &&
                            SafeDash(actor.Spec.Team,landing) && SupportedEntry(i,foe,landing) && Cast(step,direction)) return true;
                    }
                    return true;
                case "asteria":
                    // Anchor the delayed control to the visible cluster. A stationary
                    // channel is only worthwhile on a group or a committed target.
                    bool bound=TickIndex<rosterKits[foe].Rooted || TickIndex<blockActionUntil[foe];
                    if (!bound && Field(1, chooseOpener:true)) return true;
                    if (Ready(2) && hp[i]>.35f*MaxHealth(i) && dist<=skills[2].range+skills[2].radius)
                    {
                        var center=ClusterAim(i,foe,skills[2]);
                        var area=PlaceKitField(i,skills[2],center);
                        bool group=false;
                        for(int k=0;k<PlayerCount && !group;k++)
                            group=k!=foe && hp[k]>0 && motion.HeroAt(k).Spec.Team!=actor.Spec.Team &&
                                CanSeeHero(actor.Spec.Team,k) && area.Contains(motion.HeroAt(k).Position);
                        if ((bound || group) && (!TeamPlay || CanChannelHole(i, foe)) && Cast(2,center)) return true;
                    }
                    break;
                case "iskra":
                    // Follow existing stuns with the field or a projectile.
                    // Hold our own stun until the target is free, unless
                    // the primary is already within direct finishing range.
                    if (Ready(1) && dist <= skills[1].range)
                    {
                        bool holdStun = TickIndex < blockActionUntil[foe] || KitTaunter(foe, TickIndex) >= 0 ||
                            HoldControl(i, foe, skills[1]);
                        if (holdStun)
                        {
                            float raw = skills[1].damage * SkillPowerFactor(i, 1, skills[1].name_key) * SkillDamagePower(i);
                            float hit = IncomingDamage(foe, raw*IskraDirectPower(i), actor.Spec.Team, i, out _, observerTeam:actor.Spec.Team);
                            float shield = Math.Max(ActiveSkillShield(foe), ActiveNeutralShield(foe));
                            holdStun = hit - shield < hp[foe];
                        }
                        if (!holdStun && Cast(1, offset)) return true;
                    }
                    if (Field(2, chooseOpener:true)) return true;
                    break;
                case "omela":
                    // Vines arm before the pool lands. The learned alternative
                    // tries to slow the current victim before placing the field.
                    if (Field(1, chooseOpener:true) || Field(2, chooseOpener:true)) return true;
                    break;
                case "mgla":
                    // Use the instant root at melee range. Otherwise close
                    // safely before using stealth, which attacking would break.
                    if (Ready(1) && dist <= skills[1].range && !HoldControl(i, foe, skills[1]) &&
                        Cast(1, offset)) return true;
                    if (dist <= attacks[i].Range + target.Spec.BodyRadius) return true;
                    var dash = skills[0];
                    if (Ready(0) && TickIndex >= state.Rooted &&
                        dist <= dash.range + dash.radius && hp[i] / MaxHealth(i) > policy.dash_min_hp_frac)
                    {
                        var aim = DashAim(dash, offset);
                        var end = KitDashEndpoint(i, dash, aim);
                        if (Vector2.Distance(end, target.Position) <= dash.radius + target.Spec.BodyRadius &&
                            SafeDash(actor.Spec.Team, end) && SupportedEntry(i,foe,end) && Cast(0, aim)) return true;
                    }
                    if (Ready(2) && dist < policy.chase_max_dist &&
                        hp[foe] / MaxHealth(foe) < policy.chase_foe_hp_frac && TickIndex >= state.Rooted)
                        Cast(2, offset);
                    return true;
                case "strizh":
                    // Summon in leash range. If a straight roll would land
                    // near another visible enemy, test both flanks before firing.
                    if (Ready(2) && (dist <= skills[2].map_summon_leash ||
                        GoldWaveAction(i,skills[2].map_summon_leash,out _) == WaveAction.Clear ||
                        TeamPlay && dist <= attacks[i].Range && hp[i] < MaxHealth(i)*tactics!.outnumbered_health_frac) &&
                        Cast(2, offset)) return true;
                    if (Ready(1) && TickIndex >= state.Rooted && dist > 0f &&
                        dist < attacks[i].Range * policy.kite_range_frac)
                    {
                        bool Roll(Vector2 away) => CanKite(i, 1, skills[1], away) && Cast(1, away);
                        var side = new Vector2(-offset.Y, offset.X);
                        // CanKite uses the vector length as the previous gap.
                        if (Roll(-offset) || Roll(Vector2.Normalize(side - offset) * dist) ||
                            Roll(Vector2.Normalize(-side - offset) * dist)) return true;
                    }
                    break;
                default:
                    return false;
            }
            if (Ready(0) && dist <= skills[0].range) Cast(0, offset);
            return true;
        }

        // Only visible warnings and travelling shots count. In particular,
        // neither the identity nor the position of a hidden caster is needed.
        // Return a walking input, never extra speed, a dash or a teleport.
        private bool TryLearnedDodge(int i, TacticsRules rules, out Vector2 move)
        {
            move = Vector2.Zero;
            if (!HasCombatModel(i) || (kitBolts.Count == 0 && kitZones.Count == 0)) return false;
            var actor = motion.HeroAt(i);
            int team = actor.Spec.Team;
            var from = actor.Position;
            float body = actor.Spec.BodyRadius;
            const float horizon = .4f;

            bool Danger(int k, out uint next)
            {
                var zone = kitZones[k];
                next = Math.Max(zone.Field.StartsAt, TickIndex + 1);
                // A channel may still be drawn after its last damaging pulse.
                if (zone.Skill.map_channel_hits > 0)
                {
                    uint hits = (uint)zone.Skill.map_channel_hits;
                    uint interval = Math.Max(1u, (zone.Field.EndsBefore - zone.Field.StartsAt) / hits);
                    uint pulse = (next - zone.Field.StartsAt + interval - 1) / interval;
                    if (pulse >= hits) return false;
                    next = zone.Field.StartsAt + pulse * interval;
                }
                uint end = zone.IsTrap && !zone.TrapTriggered ? zone.TrapExpiresAt : zone.Field.EndsBefore;
                return next < end && next <= TickIndex + SkillTiming.Ticks(horizon) &&
                    motion.HeroAt(zone.Owner).Spec.Team != team && MapAllows(zone.Skill, HeroHit) &&
                    KitFieldVisible(k, team);
            }

            bool Clear(Vector2 step)
            {
                // Test the same tower/lair guard used by normal movement and
                // trace a short stretch of walkable ground in that direction.
                if (SafeApproach(actor, step, rules) != step) return false;
                var end = motion.ForceOtherBody(from, step, body * 2f, body);
                if (Vector2.DistanceSquared(from, end) < body * body || !SafeDash(team, end)) return false;
                for (int k = 0; k < kitZones.Count; k++)
                {
                    var field = kitZones[k].Field;
                    if (!field.Contains(from) && field.Contains(end) && Danger(k, out _)) return false;
                }
                return true;
            }

            bool squad=Squad(team);
            if(squad && TickIndex<rosterKits[i].Rooted)return false;
            float first = float.PositiveInfinity;
            Vector2 escape = Vector2.Zero;
            bool bolt = false;
            for (int k = 0; k < kitBolts.Count; k++)
            {
                var shot = kitBolts[k];
                if (motion.HeroAt(shot.Owner).Spec.Team == team || !MapAllows(shot.Skill, HeroHit)) continue;
                var p = shot.Motion;
                float seconds = Math.Min(horizon, (float)p.Life);
                if (seconds <= 0f || Vector2.Dot(from - p.Position, p.Direction) <= 0f) continue;
                var end = p.Position + p.Direction * (shot.Skill.speed * seconds);
                float hit = MapMotion.SegmentEntry(p.Position, end, from, body + shot.Skill.radius);
                if (hit * seconds >= first || !KitProjectileVisible(k, team) ||
                    (shot.Skill.projectile_terrain == "stop" &&
                     hit >= motion.ProjectileEntry(p.Position, end, shot.Skill.radius))) continue;
                first = hit * seconds;
                var side = new Vector2(-p.Direction.Y, p.Direction.X);
                escape = Vector2.Dot(from - p.Position, side) < 0f ? -side : side;
                bolt = true;
            }
            for (int k = 0; k < kitZones.Count; k++)
            {
                var field = kitZones[k].Field;
                if (!field.Contains(from) || !Danger(k, out uint next)) continue;
                float seconds = (next - TickIndex) / (float)MatchMotion.TickRate;
                if (seconds >= first) continue;
                first = seconds;
                escape = Direction(from - field.Center, actor.Facing);
                bolt = false;
            }
            if (float.IsPositiveInfinity(first) ||
                LearnedCombat(i, 1, bolt ? 1f : -1f, 1f - 2f * first / horizon) <= .1f) return false;
            if (squad)
            {
                // Check both sides. Prefer a legal step that clears more
                // telegraphs and does not walk into a second visible bolt.
                var side=new Vector2(-escape.Y,escape.X);
                int best=int.MaxValue;
                Vector2 selected=Vector2.Zero;
                void Consider(Vector2 step)
                {
                    if(best==0 || !Clear(step))return;
                    var end=motion.ForceOtherBody(from,step,body*2f,body);
                    int danger=0;
                    for(int k=0;k<kitZones.Count;k++)
                        if(kitZones[k].Field.Contains(end) && Danger(k,out _))danger++;
                    for(int k=0;k<kitBolts.Count;k++)
                    {
                        var shot=kitBolts[k];
                        if(motion.HeroAt(shot.Owner).Spec.Team==team || !MapAllows(shot.Skill,HeroHit) ||
                           !KitProjectileVisible(k,team))continue;
                        var p=shot.Motion;
                        var to=p.Position+p.Direction*(shot.Skill.speed*Math.Min(horizon,(float)p.Life));
                        float hit=MapMotion.SegmentEntry(p.Position,to,end,body+shot.Skill.radius);
                        if(hit<=1f && (shot.Skill.projectile_terrain!="stop" ||
                            hit<motion.ProjectileEntry(p.Position,to,shot.Skill.radius)))danger++;
                    }
                    if(danger<best){best=danger;selected=step;}
                }
                Consider(escape);
                Consider(Vector2.Normalize(escape+side));
                Consider(Vector2.Normalize(escape-side));
                if(bolt)Consider(-escape);
                if(selected==Vector2.Zero)return false;
                move=selected;
            }
            else if (Clear(escape)) move = escape;
            else
            {
                var flank = new Vector2(-escape.Y, escape.X);
                move = Vector2.Normalize(escape + flank);
                if (!Clear(move))
                {
                    move = Vector2.Normalize(escape - flank);
                    if (!Clear(move)) { move = Vector2.Zero; return false; }
                }
            }
            intentions[i] = BotIntent.Fight;
            RecordCombatChoice(i, 1);
            return true;
        }

        // Save phase for a disengage on a contested dive. A lone enemy can
        // still be chased when the first dash would not have reached them.
        private bool ReservePhase(int i, int foe)
        {
            var state = rosterKits[i];
            if (!SkillUnlocked(i, 3) || state.Ready[2] > TickIndex) return false;
            if (state.Cue[0] > 0 && TickIndex - state.Cue[0] <= SkillTiming.Ticks(tactics!.team_reserve_sec)) return true;
            return TacticalCountsAt(i, motion.HeroAt(foe).Position, tactics!.tactical_group_radius).VisibleEnemies > 1;
        }

        // Targeted damage is instant. Look only for a witnessed defeat at
        // the time of the finisher. The former target need no longer exist
        // in the targeting list, so this check precedes target acquisition.
        private bool TryKlinExit(int i)
        {
            var state = rosterKits[i];
            uint finish = state.Cue[2];
            if (finish == 0 || TickIndex - finish > SkillTiming.Ticks(tactics!.team_reserve_sec) ||
                !SkillUnlocked(i, 2) || state.Ready[1] > TickIndex || TickIndex < state.Rooted) return false;
            var actor = motion.HeroAt(i);
            int team = actor.Spec.Team;
            var skills = state.Spec!.skills;
            bool defeated = false;
            for (int j = 0; j < hp.Length; j++)
            {
                if (deathTick[j] != finish || motion.HeroAt(j).Spec.Team == team || !CanSeeCorpse(team, j)) continue;
                if (Vector2.Distance(actor.Position, motion.HeroAt(j).Position) <= skills[2].range + actor.Spec.BodyRadius)
                { defeated = true; break; }
            }
            if (!defeated) return false;
            int threat = Target(i, tactics.tactical_group_radius, out float gap, false);
            var home = (recallData?.Fountain(team) ?? EconomyCore(team)) - actor.Position;
            var away = threat < 0 ? home : actor.Position - motion.HeroAt(threat).Position;
            if (threat < 0)
            {
                if (SafeDash(team, actor.Position)) return false;
                gap = skills[1].range;
            }
            bool Escape(Vector2 direction)
            {
                var aim = Direction(direction, actor.Facing);
                var end = KitDashEndpoint(i, skills[1], aim);
                if (!SafeDash(team, end) || Vector2.Distance(actor.Position, end) <= actor.Spec.BodyRadius) return false;
                for (int j = 0; j < hp.Length; j++)
                    if (VisibleFoe(team, j) && Vector2.Distance(end, motion.HeroAt(j).Position) < gap + actor.Spec.BodyRadius)
                        return false;
                return TryKitCast(i, 1, aim, Vector2.Zero);
            }
            var side = new Vector2(-away.Y, away.X);
            return Escape(home) || Escape(away) || Escape(away + side) || Escape(away - side);
        }

        // Asteria stands still throughout the channel. Reject a trapped
        // position or a close attacker without a healthy front line between
        // them and the caster. A distant, uncontested shot needs no escort.
        private bool CanChannelHole(int i, int foe)
        {
            var actor = motion.HeroAt(i);
            int team = actor.Spec.Team;
            var back = Direction(actor.Position - motion.HeroAt(foe).Position, -actor.Facing);
            var side = new Vector2(-back.Y, back.X);
            bool Exit(Vector2 direction)
            {
                var point = actor.Position + Vector2.Normalize(direction) * (actor.Spec.BodyRadius * 3f);
                return motion.IsBodyLegal(point, actor.Spec.BodyRadius) &&
                    motion.ClearSight(actor.Position, point) && SafeDash(team, point);
            }
            if (!SafeDash(team, actor.Position) || (!Exit(back) && !Exit(back + side) && !Exit(back - side))) return false;
            for (int j = 0; j < hp.Length; j++)
            {
                if (!VisibleFoe(team, j)) continue;
                var enemy = motion.HeroAt(j);
                var delta = enemy.Position - actor.Position;
                float gap = delta.Length();
                if (gap > attacks[j].Range + actor.Spec.BodyRadius + enemy.Spec.MoveSpeed * tactics!.team_reserve_sec) continue;
                bool covered = false;
                for (int k = 0; k < hp.Length; k++)
                {
                    var ally = motion.HeroAt(k);
                    if (k == i || ally.Spec.Team != team || hp[k] < MaxHealth(k) * tactics.retreat_hp_frac ||
                        PositionRole(k) is not (ArenaRole.Exp or ArenaRole.Roam) || recovering[k] ||
                        TickIndex < blockActionUntil[k] || recall?.Active(k) == true) continue;
                    if (Vector2.Distance(ally.Position, enemy.Position) < gap &&
                        Vector2.Distance(ally.Position, actor.Position) < gap &&
                        motion.ClearSight(ally.Position, enemy.Position)) { covered = true; break; }
                }
                if (!covered) return false;
            }
            return true;
        }

        private bool SupportedEntry(int i, int foe, Vector2 landing)
        {
            if (!TeamPlay || hp[foe] <= MaxHealth(foe)*tactics!.dive_finish_hp_frac) return true;
            var local = TacticalCountsAt(i, landing, tactics!.tactical_group_radius);
            return local.VisibleEnemies <= local.Allies;
        }

        // A healthy solo opponent can roll away. Wait for a volley
        // covering the wave too, unless the target is already committed.
        private bool VeyaVolleyWindow(int i, int foe, float dist, Vector2 offset, KitSkill skill)
        {
            if (!TeamPlay || TickIndex >= roleOpeningTicks || PositionRole(i) != ArenaRole.Gold ||
                dist <= tactics!.support_kite_range || hp[foe] <= MaxHealth(foe) * tactics.objective_min_hp_frac ||
                LocalTacticalCounts(i, tactics.team_focus_radius).VisibleEnemies != 1) return true;
            int team = motion.HeroAt(i).Spec.Team;
            var field = PlaceKitField(i, skill, offset / skill.range);
            for (int k = 0; k < Lanes!.Creeps.Count; k++)
            {
                var c = Lanes.Creeps[k];
                if (c.Team != team && c.Health > 0f && !c.IsSummon && field.Contains(c.Position) &&
                    CanSeePoint(team, c.Position, c.BodyRadius)) return true;
            }
            return false;
        }

        private bool InHostileVolley(int i)
        {
            var actor = motion.HeroAt(i);
            foreach (var zone in kitZones)
                if (zone.Skill.map_channel_hits > 0 && zone.Field.EndsBefore > TickIndex &&
                    VisibleFoe(actor.Spec.Team, zone.Owner) && zone.Field.Contains(actor.Position)) return true;
            return false;
        }

        // Test a small set of legal centers with the same map clamping as
        // the actual cast. Never sacrifice the primary for a speculative hit.
        private Vector2 ClusterAim(int owner, int primary, KitSkill skill)
        {
            var actor = motion.HeroAt(owner);
            var pull = PullDestination(owner, primary);
            var anchor = pull ?? motion.HeroAt(primary).Position;
            var point = anchor;
            // Cover the target now and when the trap arms, so an allied
            // follow-up need not guess the exit direction. A committed
            // hook takes precedence over walking predictions.
            if (TeamPlay && !pull.HasValue && skill.map_trap_lifetime_sec > 0f && observedStep.Length > primary)
            {
                var drift = observedStep[primary] * SkillTiming.Ticks(skill.windup_sec);
                if (drift.LengthSquared() <= skill.radius * skill.radius &&
                    PlaceKitField(owner, skill, (anchor + drift - actor.Position) / skill.range).Contains(anchor))
                    point += drift;
            }
            Vector2 best = (point - actor.Position) / skill.range;
            int Count(SkillTiming.Field area)
            {
                int count = 0;
                for (int k = 0; k < PlayerCount; k++)
                {
                    var candidate = motion.HeroAt(k);
                    if (hp[k] > 0f && candidate.Spec.Team != actor.Spec.Team &&
                        area.Contains(candidate.Position) && CanSeeHero(actor.Spec.Team, k)) count++;
                }
                return count;
            }
            int covered = Count(PlaceKitField(owner, skill, best));
            for (int j = 0; j < PlayerCount; j++)
            {
                var other = motion.HeroAt(j);
                if (j == primary || hp[j] <= 0f || other.Spec.Team == actor.Spec.Team ||
                    !CanSeeHero(actor.Spec.Team, j)) continue;
                var aim = ((point + other.Position) * .5f - actor.Position) / skill.range;
                var area = PlaceKitField(owner, skill, aim);
                if (!area.Contains(point) || !area.Contains(anchor) || !area.Contains(other.Position)) continue;
                int count = Count(area);
                if (count > covered) { covered = count; best = aim; }
            }
            return best;
        }
    }
}
