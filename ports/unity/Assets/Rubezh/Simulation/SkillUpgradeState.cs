#nullable enable
using System;

namespace Rubezh.Simulation
{
    // Match-local offers. Timing and scaling come from the adapted original upgrades.json.
    public sealed class SkillUpgradeState
    {
        public enum Choice { None, Potency, Tempo }

        [Serializable] public sealed class Tier { public int level, skill_slot; }

        [Serializable] public sealed class Role
        {
            public string @default = "";
            public float bot_potency_chance;
        }

        [Serializable] public sealed class Roles
        {
            public Role? mage, tank, fighter, marksman, assassin, support;
            internal Role? Get(string role) => role switch
            {
                "mage" => mage, "tank" => tank, "fighter" => fighter,
                "marksman" => marksman, "assassin" => assassin, "support" => support,
                _ => null
            };
        }

        [Serializable] public sealed class SkillPower
        {
            public string key = "";
            public float value;
        }

        [Serializable] public sealed class Rules
        {
            public bool enabled;
            public float rank_step, choice_sec, bot_choice_delay_sec, potency_multiplier, cooldown_multiplier;
            public Tier[] tiers = Array.Empty<Tier>();
            public Roles roles = new Roles();
            public Role fallback_role = new Role();
            public float[] power_by_slot = Array.Empty<float>(), cooldown_by_slot = Array.Empty<float>();
            public SkillPower[] power_by_skill = Array.Empty<SkillPower>();
        }

        public readonly struct Offer
        {
            public readonly int Level, Slot;
            public readonly uint Until, BotReady;
            internal Offer(Tier tier, uint tick, uint duration, uint botDelay)
            { Level = tier.level; Slot = tier.skill_slot; Until = tick + duration; BotReady = tick + botDelay; }
        }

        private readonly Rules rules;
        private readonly Offer?[] pending;
        private readonly Choice[,] choices;
        private readonly int[] levels, milestones = new int[Slots];
        private readonly float rankStep;
        public const int FinalRank = 4;
        private readonly uint duration, botDelay, seed;
        private readonly uint[] botKeys;
        private const int Slots = 3;

        public bool Enabled => duration > 0;
        public SkillUpgradeState(Rules rules, int heroCount, uint matchSeed, bool ranked = false)
        {
            this.rules = rules;
            pending = new Offer?[heroCount];
            choices = new Choice[heroCount, Slots];
            levels = new int[heroCount];
            if (!(rules.rank_step >= 0f && rules.rank_step <= .04f))
                throw new ArgumentOutOfRangeException(nameof(rules.rank_step));
            rankStep = ranked ? rules.rank_step : 0f;
            foreach (var tier in rules.tiers)
                if ((uint)tier.skill_slot < Slots) milestones[tier.skill_slot] = tier.level;
            seed = matchSeed;
            botKeys = new uint[heroCount];
            for(int i=0;i<heroCount;i++)botKeys[i]=(uint)(i+1);
            if (rules.enabled && rules.choice_sec > 0 && rules.tiers.Length > 0)
            {
                duration = ToTicks(rules.choice_sec, 1);
                botDelay = Math.Min(duration - 1, ToTicks(rules.bot_choice_delay_sec, 0));
            }
        }

        public Offer? Pending(int hero) => pending[hero];
        public Choice Chosen(int hero, int slot) => choices[hero, slot];

        public bool Choose(int hero, int level, Choice choice, uint tick)
        {
            if (!Enabled || (choice != Choice.Potency && choice != Choice.Tempo)) return false;
            if (!(pending[hero] is Offer offer) || level != offer.Level || tick >= offer.Until) return false;
            Commit(hero, offer, choice);
            return true;
        }

        public void Advance(int hero, int level, uint tick, string role, bool bot)
        {
            if (!Enabled) return;
            levels[hero] = level;
            var roleRules = rules.roles.Get(role) ?? rules.fallback_role;
            if (pending[hero] is Offer offer)
            {
                if (tick >= offer.Until) Commit(hero, offer, roleRules.@default == "tempo" ? Choice.Tempo : Choice.Potency);
                else if (bot && tick >= offer.BotReady)
                    Commit(hero, offer, BotRoll(hero, offer.Level) < roleRules.bot_potency_chance ? Choice.Potency : Choice.Tempo);
            }
            if (pending[hero].HasValue) return;
            foreach (Tier tier in rules.tiers)
            {
                if (tier.level <= 0 || tier.skill_slot < 0 || tier.skill_slot >= Slots || level < tier.level ||
                    Chosen(hero, tier.skill_slot) != Choice.None) continue;
                pending[hero] = new Offer(tier, tick, duration, botDelay);
                // Support the canonical edge case of zero-delay bots.
                if (bot && botDelay == 0 && pending[hero] is Offer row)
                    Commit(hero, row, BotRoll(hero, row.Level) < roleRules.bot_potency_chance ? Choice.Potency : Choice.Tempo);
                return;
            }
        }

        // Rank I is playable from spawn. Choosing a branch grants rank II,
        // with two automatic steps based on hero level, even after a late pick.
        public int Rank(int hero, int slot) => Chosen(hero,slot) == Choice.None
            ? 1 : OfferedRank(slot, levels[hero]);
        public int OfferedRank(int slot, int level) => rankStep == 0f ? 2 :
            Math.Clamp(2 + level - milestones[slot], 2, FinalRank);
        private float Growth(int rank) => (Math.Clamp(rank, 2, FinalRank) - 2) * rankStep;
        public float RemainingGrowth(int rank) => Growth(FinalRank) - Growth(rank);

        public float Power(int hero, int slot, string skillNameKey)
        {
            return Chosen(hero,slot)==Choice.Potency?PowerPreview(slot,skillNameKey,Rank(hero,slot)):1f;
        }
        internal float PowerPreview(int slot,string skillNameKey,int rank=2)
        {
            foreach (SkillPower entry in rules.power_by_skill)
                if (entry.key == skillNameKey) return entry.value + Growth(rank);
            return (slot < rules.power_by_slot.Length ? rules.power_by_slot[slot] : rules.potency_multiplier) + Growth(rank);
        }

        public float Cooldown(int hero, int slot)
        {
            return Chosen(hero,slot)==Choice.Tempo?TempoPreview(slot,Rank(hero,slot)):1f;
        }
        internal float TempoPreview(int slot,int rank=2)
        {
            return (slot < rules.cooldown_by_slot.Length ? rules.cooldown_by_slot[slot] : rules.cooldown_multiplier) - Growth(rank);
        }

        private void Commit(int hero, Offer offer, Choice choice)
        { choices[hero, offer.Slot] = choice; pending[hero] = null; }

        private static uint ToTicks(float seconds, uint minimum) =>
            Math.Max(minimum, (uint)Math.Round(Math.Max(0f, seconds) * MatchMotion.TickRate, MidpointRounding.AwayFromZero));

        // Match a bot's progression to its kit when sides or draft slots are
        // exchanged. A stable string fold also survives IL2CPP / .NET replays.
        internal void BindBotKit(int hero,string id)
        {
            if(string.IsNullOrEmpty(id))return;
            uint key=2166136261u;
            foreach(char c in id)key=unchecked((key^c)*16777619u);
            botKeys[hero]=key;
        }

        private double BotRoll(int hero, int level)
        {
            uint x = unchecked(seed + botKeys[hero] * 0x9e3779b9u + (uint)level * 0x85ebca6bu);
            x ^= x >> 16;
            x = unchecked(x * 0x7feb352du);
            x ^= x >> 15;
            x = unchecked(x * 0x846ca68bu);
            return (x ^ (x >> 16)) / 4294967296.0;
        }
    }
}
