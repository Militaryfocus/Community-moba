#nullable enable
using System;

namespace Rubezh.Simulation
{
    // A repeatable pre-match scenario. No crits, actives, proc damage,
    // penetration, temporary shields, jungle rewards or healing.
    public readonly struct HeroAttributes
    {
        public readonly float Health, Attack, Rate, Range, Speed, Armor, MagicResist;
        public readonly float PhysicalHealth, MagicHealth, Dps, CooldownReduction, Guard;

        public HeroAttributes(MatchEconomy.ProgressionRules rules, int level, float hp,
            float damage, float interval, float range, float speed, float guard, MatchEconomy? build = null, string heroId = "")
        {
            if (level < 1 || level > rules.MaxLevel) throw new ArgumentOutOfRangeException(nameof(level));
            if (!(guard >= 0f && guard < 1f)) throw new ArgumentOutOfRangeException(nameof(guard));
            var gear = build?.Bonus(0) ?? default;
            var effects = build?.Traits(0) ?? default;
            var profile = rules.Profile(heroId);
            if (profile != null) effects = profile.WithDefense(effects, level);
            Health = rules.HealthAt(hp, level, profile) + gear.Hp;
            Attack = (damage + gear.AttackDamage) * rules.AttackAt(level, profile);
            Rate = OfflineSkirmish.AttacksPerSecond(interval / (1f + Math.Clamp(effects.attack_speed, 0f, 1f)));
            Dps = Attack * Rate;
            Range = range;
            Speed = speed + gear.MoveSpeed;
            Armor = effects.armor;
            MagicResist = effects.magic_resist;
            CooldownReduction = 1f - (build?.CooldownFactor(0) ?? 1f);
            Guard = guard;
            // A one-point hit stays below the burst threshold for every hero.
            PhysicalHealth = Health / (effects.Taken(1f, Health, false, default) * (1f - guard));
            MagicHealth = Health / (effects.Taken(1f, Health, true, default) * (1f - guard));
        }
    }
}
