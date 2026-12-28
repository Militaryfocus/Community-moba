#nullable enable
using System;

namespace Rubezh.Simulation
{
    // Match-local offers. Timing and scaling come from the adapted original upgrades.json.
    public sealed class SkillUpgradeState
    {
        public enum Choice { None, Potency, Tempo }

        [Serializable] public sealed class Tier
        {
            public int level, skill_slot;
            // Each entry is the hero level at which this skill earns a rank.
            public int[] rank_levels = Array.Empty<int>();
        }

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
        private readonly int[] levels;
        private readonly int[][]? schedule;
        private readonly float rankStep;
        private bool practice;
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
            Array.Fill(levels, 1);
            // Fixtures without a level schedule support branch selection only.
            // A partial schedule must never leave a live hero with a missing skill.
            if (ranked && rules.enabled && Array.Exists(rules.tiers, t => t.rank_levels?.Length > 0))
            {
                schedule = ValidateSchedule(rules.tiers);
                rankStep = rules.rank_step;
            }
            seed = matchSeed;
            botKeys = new uint[heroCount];
            for(int i=0;i<heroCount;i++)botKeys[i]=(uint)(i+1);
            if (rules.enabled && rules.choice_sec > 0 && rules.tiers.Length > 0)
            {
                duration = ToTicks(rules.choice_sec, 1);
                botDelay = Math.Min(duration - 1, ToTicks(rules.bot_choice_delay_sec, 0));
            }
        }

        private static int[][] ValidateSchedule(Tier[] tiers)
        {
            var result = new int[Slots][];
            var used = new bool[MatchEconomy.LevelCap + 1];
            int count = 0, priorTier = 0;
            foreach (var tier in tiers)
            {
                int slot = tier.skill_slot;
                var ranks = tier.rank_levels;
                if ((uint)slot >= Slots || result[slot] != null || ranks == null ||
                    ranks.Length != (slot == 2 ? 3 : 6) || ranks[1] != tier.level || tier.level <= priorTier)
                    throw new ArgumentException("Skill tiers must describe ordered second ranks and complete paths.");
                int previous = 0;
                foreach (int level in ranks)
                {
                    if (level <= previous || level > MatchEconomy.LevelCap || used[level])
                        throw new ArgumentException("Assign exactly one skill rank per hero level.");
                    used[level] = true;
                    previous = level;
                    count++;
                }
                priorTier = tier.level;
                result[slot] = (int[])ranks.Clone();
            }
            if (count != MatchEconomy.LevelCap || result[0][0] != 1 || result[1][0] != 2 || result[2][0] != 4)
                throw new ArgumentException("Missing skill ranks or opening levels.");
            return result;
        }

        internal void UnlockForPractice() => practice = true;
        public int UnlockLevel(int slot) => practice || schedule == null ? 1 : schedule[slot][0];
        public int MaxRank(int slot) => schedule == null ? 2 : schedule[slot].Length;
        public int FinalLevel(int slot) => schedule == null ? 0 : schedule[slot][schedule[slot].Length - 1];

        public Offer? Pending(int hero) => pending[hero];
        public Choice Chosen(int hero, int slot) => choices[hero, slot];
        public Choice AutomaticChoice(string role) =>
            (rules.roles.Get(role) ?? rules.fallback_role).@default == "tempo" ? Choice.Tempo : Choice.Potency;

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
            levels[hero] = Math.Max(levels[hero], level);
            var roleRules = rules.roles.Get(role) ?? rules.fallback_role;
            if (pending[hero] is Offer offer)
            {
                if (tick >= offer.Until) Commit(hero, offer, AutomaticChoice(role));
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

        // A level always awards its rank, even while a branch choice is
        // pending. Potency or Tempo takes effect only after committing it.
        public int Rank(int hero, int slot) => schedule != null
            ? OfferedRank(slot, levels[hero]) : Chosen(hero,slot) == Choice.None ? 1 : 2;
        public int OfferedRank(int slot, int level)
        {
            if (schedule == null) return 2;
            var path = schedule[slot];
            int rank = 0;
            while (rank < path.Length && path[rank] <= level) rank++;
            return practice ? Math.Max(1, rank) : rank;
        }
        private float Growth(int slot, int rank) => (Math.Clamp(rank, 2, MaxRank(slot)) - 2) * rankStep;
        public float RemainingGrowth(int slot, int rank) => Growth(slot, MaxRank(slot)) - Growth(slot, rank);

        public float Power(int hero, int slot, string skillNameKey)
        {
            return Chosen(hero,slot)==Choice.Potency?PowerPreview(slot,skillNameKey,Rank(hero,slot)):1f;
        }
        internal float PowerPreview(int slot,string skillNameKey,int rank=2)
        {
            foreach (SkillPower entry in rules.power_by_skill)
                if (entry.key == skillNameKey) return entry.value + Growth(slot, rank);
            return (slot < rules.power_by_slot.Length ? rules.power_by_slot[slot] : rules.potency_multiplier) + Growth(slot, rank);
        }

        public float Cooldown(int hero, int slot)
        {
            return Chosen(hero,slot)==Choice.Tempo?TempoPreview(slot,Rank(hero,slot)):1f;
        }
        internal float TempoPreview(int slot,int rank=2)
        {
            return (slot < rules.cooldown_by_slot.Length ? rules.cooldown_by_slot[slot] : rules.cooldown_multiplier) - Growth(slot, rank);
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
