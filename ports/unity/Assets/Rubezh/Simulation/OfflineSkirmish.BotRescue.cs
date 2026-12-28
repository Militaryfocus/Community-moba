#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        // Called only during a fight with a visible enemy. A protected ally
        // does not prevent the bot from helping a second exposed teammate.
        private bool TryRescueCombo(int i, KitBotPolicy policy, int foe, float dist)
        {
            var state = rosterKits[i];
            var kit = state.Spec!;
            if (kit.id is not ("tikhon" or "lada")) return false;
            var actor = motion.HeroAt(i);
            bool Ready(int slot) => SkillUnlocked(i, slot + 1) && CanFundSkill(i,slot+1) && TickIndex >= state.Ready[slot];
            bool priest = kit.id == "tikhon";
            int healSlot = priest ? 0 : 2;
            var heal = kit.skills[healSlot];
            var second = kit.skills[1];
            if (priest && Ready(1))
            {
                // A tap is the only way to shield oneself. For an ally
                // verify the actual stick resolver, including collinear seats.
                float ward = second.amount * LevelPower(i) * SkillPowerFactor(i, 1, second.name_key);
                int target = -1;
                float lowest = float.PositiveInfinity;
                Vector2? wardAim = null;
                for (int j = 0; j < hp.Length; j++)
                {
                    if (hp[j] <= 0f || motion.HeroAt(j).Spec.Team != actor.Spec.Team || ActiveSkillShield(j) > 0f) continue;
                    var offset = motion.HeroAt(j).Position - actor.Position;
                    if (offset.LengthSquared() > second.range * second.range) continue;
                    // River shields and wards absorb in parallel, never additively.
                    float shield = TeamPlay ? ActiveNeutralShield(j) : 0f;
                    if (shield >= ward) continue;
                    float fraction = (hp[j] + shield) / MaxHealth(j);
                    if (fraction >= Math.Max(policy.self_shield_hp_frac, policy.support_hp_frac) ||
                        Target(j, policy.self_shield_foe_dist, out _, false) < 0) continue;
                    float damage = 0f;
                    if (TeamPlay)
                    {
                        var ally = motion.HeroAt(j);
                        for (int k = 0; k < hp.Length; k++)
                        {
                            if (!VisibleFoe(actor.Spec.Team, k) || TickIndex < blockActionUntil[k] ||
                                Vector2.Distance(motion.HeroAt(k).Position, ally.Position) > attacks[k].Range + ally.Spec.BodyRadius)
                                continue;
                            damage += IncomingDamage(j, BasicPreview(k), motion.HeroAt(k).Spec.Team,
                                k, out _, basic:true);
                        }
                    }
                    bool exposed = damage > 0f;
                    float limit = j == i ? policy.self_shield_hp_frac : policy.support_hp_frac;
                    if (exposed && j != i) limit = Math.Max(limit, policy.self_shield_hp_frac);
                    if (fraction >= limit) continue;
                    // Estimate health after the next visible basic hit. An
                    // assassin already in contact outranks a distant threat.
                    float risk = fraction - damage / MaxHealth(j);
                    if (risk >= lowest) continue;
                    Vector2? aim = j == i ? null : offset;
                    if (ShieldTarget(i, second.range, aim) != j) continue;
                    lowest = risk;
                    target = j;
                    wardAim = aim;
                }
                if (target >= 0 && TryKitCast(i, 1, wardAim, Vector2.Zero)) return true;
            }
            if (Ready(healSlot))
            {
                // Lada can restore several full portions at once. Tikhon's
                // shared pool is saved for a teammate below the rescue limit.
                float restored = 0f;
                bool urgent = false;
                float portion = heal.amount * LevelPower(i) * SkillPowerFactor(i, healSlot, heal.name_key);
                for (int j = 0; j < hp.Length; j++)
                {
                    var ally = motion.HeroAt(j);
                    if (hp[j] <= 0f || ally.Spec.Team != actor.Spec.Team ||
                        Vector2.DistanceSquared(actor.Position, ally.Position) > heal.radius * heal.radius) continue;
                    float maximum = MaxHealth(j);
                    // Three partial wounds can be worth two full heals.
                    restored += Math.Min(maximum - hp[j], portion) * HealRate(j);
                    if (hp[j] / maximum < policy.support_hp_frac) urgent = true;
                }
                if ((urgent || (!priest && restored >= 2f * portion)) && TryKitCast(i, healSlot, null, Vector2.Zero)) return true;
            }

            var enemy = motion.HeroAt(foe);
            if (priest)
            {
                if (!Ready(2)) return true;
                // Interrupt a visible wind-up before stunning a closer idle
                // enemy. Never suppress a second target with overlapping CC.
                MapSkillTarget? choice = null;
                float nearest = float.PositiveInfinity;
                bool interrupt = false;
                for (int j = 0; j < hp.Length; j++)
                {
                    var other = motion.HeroAt(j);
                    if (hp[j] <= 0f || other.Spec.Team == actor.Spec.Team || !CanSeeHero(actor.Spec.Team, j) ||
                        TickIndex < blockActionUntil[j] || KitTaunter(j, TickIndex) >= 0 ||
                        HoldControl(i, j, kit.skills[2])) continue;
                    float d = Vector2.Distance(actor.Position, other.Position);
                    bool casting = KitCasting(j, TickIndex);
                    if (d > kit.skills[2].range || (casting == interrupt ? d >= nearest : !casting)) continue;
                    // A nearer collinear hero can intercept this gesture.
                    // Check the same resolver used by a human before committing.
                    var selected = SelectMapSkillTarget(i, kit.skills[2], kit.skills[2].range, other.Position - actor.Position);
                    if (!selected.HasValue || selected.Value.Kind != CastTargetKind.Hero || selected.Value.Index != j) continue;
                    choice = selected;
                    nearest = d;
                    interrupt = casting;
                }
                if (choice.HasValue) TryKitCast(i, 2, choice.Value.Point - actor.Position, Vector2.Zero, choice);
                return true;
            }

            // Bite when already in reach. Save the leap for closing a real
            // gap, and avoid spending it to enter a visible enemy group alone.
            var delta = enemy.Position - actor.Position;
            if (dist <= second.range)
            {
                if (Ready(1)) TryKitCast(i, 1, delta, Vector2.Zero);
                return true;
            }
            var leap = kit.skills[0];
            if (!Ready(0) || TickIndex < state.Rooted || hp[i] / MaxHealth(i) <= policy.dash_min_hp_frac ||
                dist > leap.range + leap.radius) return true;
            var jump = DashAim(leap, delta);
            var landing = KitDashEndpoint(i, leap, jump);
            if (Vector2.Distance(landing, enemy.Position) > leap.radius + enemy.Spec.BodyRadius ||
                !SafeDash(actor.Spec.Team, landing)) return true;
            var local = TacticalCountsAt(i, landing, tactics!.tactical_group_radius);
            if (TeamPlay ? local.VisibleEnemies > local.Allies :
                local.VisibleEnemies >= local.Allies + Math.Max(1, tactics.outnumbered_margin)) return true;
            TryKitCast(i, 0, jump, Vector2.Zero);
            return true;
        }
    }
}
