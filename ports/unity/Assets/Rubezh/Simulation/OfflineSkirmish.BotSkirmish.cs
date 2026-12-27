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
            bool Ready(int slot) => TickIndex >= state.Ready[slot];
            bool Cast(int slot, Vector2 aim) => TryKitCast(i, slot, aim, Vector2.Zero);
            bool Field(int slot)
            {
                var s = skills[slot];
                return Ready(slot) && dist <= s.range + s.radius && !HoldControl(i, foe, s) &&
                    Cast(slot, ClusterAim(i, foe, s));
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
                    if (TickIndex<rosterKits[foe].Slowed || TickIndex<rosterKits[foe].Rooted ||
                        TickIndex<blockActionUntil[foe] || dist<=attacks[i].Range) Field(2);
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
                    if (!bound && Field(1)) return true;
                    if (Ready(2) && hp[i]>.35f*MaxHealth(i) && dist<=skills[2].range+skills[2].radius)
                    {
                        var center=ClusterAim(i,foe,skills[2]);
                        var area=PlaceKitField(i,skills[2],center);
                        bool group=false;
                        for(int k=0;k<PlayerCount && !group;k++)
                            group=k!=foe && hp[k]>0 && motion.HeroAt(k).Spec.Team!=actor.Spec.Team &&
                                CanSeeHero(actor.Spec.Team,k) && area.Contains(motion.HeroAt(k).Position);
                        if((bound || group) && Cast(2,center)) return true;
                    }
                    break;
                case "iskra":
                    // Follow existing stuns with the delayed field first.
                    // Hold our own stun until the target is free, unless
                    // the primary is already within direct finishing range.
                    if (Ready(1) && dist <= skills[1].range)
                    {
                        bool holdStun = TickIndex < blockActionUntil[foe] || KitTaunter(foe, TickIndex) >= 0 ||
                            HoldControl(i, foe, skills[1]);
                        if (holdStun)
                        {
                            float raw = skills[1].damage * SkillPowerFactor(i, 1, skills[1].name_key) * SkillDamagePower(i);
                            float hit = IncomingDamage(foe, raw*IskraDirectPower(i), actor.Spec.Team, i, out _);
                            float shield = Math.Max(ActiveSkillShield(foe), ActiveNeutralShield(foe));
                            holdStun = hit - shield < hp[foe];
                        }
                        if (!holdStun && Cast(1, offset)) return true;
                    }
                    if (Field(2)) return true;
                    break;
                case "omela":
                    // Vines arm before the pool lands. Keep thorn available
                    // for opponents outside trap range or after placing both.
                    if (Field(1) || Field(2)) return true;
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
                    if (Ready(2) && dist <= skills[2].map_summon_leash && Cast(2, offset)) return true;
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

        private bool SupportedEntry(int i, int foe, Vector2 landing)
        {
            if (!TeamPlay || hp[foe] <= MaxHealth(foe)*tactics!.dive_finish_hp_frac) return true;
            var local = TacticalCountsAt(i, landing, tactics!.tactical_group_radius);
            return local.VisibleEnemies <= local.Allies;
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
            var point = PullDestination(owner,primary) ?? motion.HeroAt(primary).Position;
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
                if (!area.Contains(point) || !area.Contains(other.Position)) continue;
                int count = Count(area);
                if (count > covered) { covered = count; best = aim; }
            }
            return best;
        }
    }
}
