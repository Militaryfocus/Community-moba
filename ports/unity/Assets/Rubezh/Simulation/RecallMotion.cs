#nullable enable
using System;

namespace Rubezh.Simulation
{
    internal sealed class RecallMotion
    {
        private readonly uint[] ends, ready, lastDamage;
        private readonly uint channel, cooldown, regenDelay;
        private readonly OfflineSkirmish.RecallData cfg;

        public RecallMotion(OfflineSkirmish.RecallData cfg, int count)
        {
            if (float.IsNaN(cfg.FountainRegenFraction) || float.IsInfinity(cfg.FountainRegenFraction) || cfg.FountainRegenFraction < 0f || cfg.FountainRegenFraction > 1f)
                throw new ArgumentOutOfRangeException(nameof(cfg.FountainRegenFraction));
            this.cfg = cfg;
            ends = new uint[count]; ready = new uint[count]; lastDamage = new uint[count];
            channel = Math.Max(1u, SkillTiming.Ticks(cfg.channel_sec));
            cooldown = Math.Max(channel, SkillTiming.Ticks(cfg.cooldown_sec));
            regenDelay = SkillTiming.Ticks(cfg.regen_delay_sec);
        }

        public bool Active(int i) => ends[i] != 0;
        public (uint End, uint Ready, uint Duration) Status(int i) => (ends[i], ready[i], channel);
        public void Input(int i, uint tick, bool start, bool blocked, bool atBase)
        {
            if (blocked) ends[i] = 0;
            else if (cfg.enabled && start && !atBase && !Active(i) && tick >= ready[i])
            {
                ends[i] = tick + channel;
                ready[i] = tick + cooldown;
            }
        }

        public void Interrupt(int i) => ends[i] = 0;

        public void Damaged(int i, uint tick)
        {
            lastDamage[i] = tick;
            Interrupt(i);
        }

        public bool Complete(int i, uint tick, bool blocked)
        {
            if (blocked) Interrupt(i);
            if (!Active(i) || tick < ends[i]) return false;
            Interrupt(i);
            return true;
        }

        public float Regeneration(int i, uint tick, bool atBase, float maxHealth)
        {
            if (atBase)
            {
                // In the authored Unity map, all heroes heal by the same
                // fraction of maximum HP. Legacy maps retain the fixed rate.
                return (cfg.FountainRegenFraction > 0f
                    ? maxHealth * cfg.FountainRegenFraction : cfg.FountainRegen) / MatchMotion.TickRate;
            }
            if (!cfg.enabled || tick - lastDamage[i] < regenDelay) return 0f;
            return maxHealth * cfg.regen_hp_fraction_per_sec / MatchMotion.TickRate;
        }
    }
}
