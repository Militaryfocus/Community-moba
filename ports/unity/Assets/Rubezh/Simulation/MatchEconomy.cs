#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Match-local wallets and progression. DTO field names mirror the original balance JSON.
    public sealed class MatchEconomy
    {
        public enum GoldReward { Creep, Hero, Tower, Camp, RiverSpirit, Guardian }
        public enum XpReward { Tower, Camp, Guardian }

        [Serializable] public sealed class EconomyRules
        {
            public bool enabled, allow_duplicates;
            public int starting_gold, item_slots, creep_last_hit_gold, hero_kill_gold, tower_team_gold,
                camp_last_hit_gold, river_spirit_team_gold, strazh_team_gold;
            public double passive_gold_per_sec;
            // Opt-in via actual map-role assignment; reference-informed,
            // authored project scale, not a claim of exact MLBB parameters.
            public bool map_role_economy;
            public float jungle_lane_window_sec, jungle_solo_lane_fraction, roam_solo_window_sec,
                roam_solo_fraction, roam_shared_fraction, assist_gold_fraction,
                jungle_stack_attack, jungle_stack_hp, early_respawn_multiplier, early_respawn_until_sec;
            public int jungle_max_stacks;
            public float roam_damage_gold, roam_damage_xp, roam_damage_interval_sec, roam_reveal_gold, roam_reveal_xp, roam_reveal_interval_sec;
            public float bounty_comeback_gold_gap, bounty_comeback_gold_bonus, bounty_gold_max;
        }

        [Serializable] public sealed class ProgressionRules
        {
            public int max_level;
            public double[] xp_to_level = Array.Empty<double>();
            public float hp_per_level_frac, damage_per_level_frac, xp_share_radius, xp_share_bonus;
            public double xp_creep, xp_hero_base, xp_hero_per_level, xp_comeback_per_level, xp_assist_frac,
                xp_tower_team, xp_strazh_team, xp_camp, xp_trickle_per_sec;
            public float respawn_base_sec, respawn_per_level_sec, respawn_per_minute_sec, respawn_max_sec;
        }

        [Serializable] public sealed class Item
        {
            public int id, price;
            public string key = "";
            public float attack_damage, hp, move_speed, cooldown_reduction;
        }

        [Serializable] public sealed class Plans
        {
            public int[] mage = Array.Empty<int>(), tank = Array.Empty<int>(), fighter = Array.Empty<int>(),
                marksman = Array.Empty<int>(), assassin = Array.Empty<int>(), support = Array.Empty<int>();
            internal int[] ForRole(string role) => role switch
            {
                "mage" => mage, "tank" => tank, "fighter" => fighter,
                "marksman" => marksman, "assassin" => assassin, "support" => support,
                _ => Array.Empty<int>()
            };
        }

        [Serializable] public sealed class ItemRules
        {
            public Item[] items = Array.Empty<Item>();
            public Plans bot_plans = new Plans();
        }

        [Serializable] public sealed class BountyRules
        {
            public int wanted_streak, bonus_above_kills, comeback_level_gap;
            public float extra_per_kill, max_multiplier, comeback_bonus;
        }

        public sealed class Config
        {
            public readonly EconomyRules Economy;
            public readonly ProgressionRules Progression;
            public readonly ItemRules Items;
            public readonly BountyRules? Bounty;
            public Config(EconomyRules economy, ProgressionRules progression, ItemRules items, BountyRules? bounty = null)
            { Economy = economy; Progression = progression; Items = items; Bounty = bounty; }
        }

        public readonly struct Bonuses
        {
            public readonly float AttackDamage, Hp, MoveSpeed, CooldownReduction;
            internal Bonuses(float attackDamage, float hp, float moveSpeed, float reduction)
            { AttackDamage = attackDamage; Hp = hp; MoveSpeed = moveSpeed; CooldownReduction = reduction; }
        }

        private sealed class Wallet
        {
            public long GoldMilli, EarnedMilli;
            public int JungleStacks;
            public ArenaRole? Position;
            public double Xp;
            public int Level = 1, Team = -1, Streak, OwnedCount;
            public uint LevelUpTick;
            public bool Open;
            public string Role = "";
            public readonly int[] Owned = new int[3];
            public Bonuses Gear;
        }

        private const int Milli = 1000;
        private readonly Config config;
        private readonly Wallet[] wallets;
        private readonly Dictionary<int, Item> catalog = new Dictionary<int, Item>();
        private readonly long rateMilli;
        private readonly int maxLevel;
        private uint lastIncomeTick, lastXpTick;
        private bool mapRolesEnabled, frozen;
        public bool Frozen => frozen;
        public bool MapRolesEnabled => mapRolesEnabled;
        public EconomyRules RoleRules => config.Economy;

        public bool Enabled { get; }
        public int SlotCount { get; }
        public float XpShareRadius => config.Progression.xp_share_radius;
        public IReadOnlyList<Item> Items => config.Items.items;
        public MatchEconomy(Config config, int heroCount, uint matchSeed = 0)
        {
            this.config = config;
            wallets = new Wallet[heroCount];
            for (int i = 0; i < heroCount; i++) wallets[i] = new Wallet();
            foreach (Item item in config.Items.items)
                if (item.id > 0 && item.id <= byte.MaxValue && item.price > 0) catalog[item.id] = item;
            SlotCount = Math.Clamp(config.Economy.item_slots, 0, 3);
            Enabled = config.Economy.enabled && SlotCount > 0 && catalog.Count > 0;
            rateMilli = (long)Math.Round(Math.Max(0.0, config.Economy.passive_gold_per_sec) * Milli,
                MidpointRounding.AwayFromZero);
            maxLevel = Math.Clamp(config.Progression.max_level, 1, Math.Max(1, config.Progression.xp_to_level.Length));
        }

        public void Open(int hero, string role, int team = -1)
        {
            var w = wallets[hero];
            if (w.Open || frozen) return;
            w.Role = role; w.Team = team; w.Open = true;
            if (Enabled) w.GoldMilli = w.EarnedMilli = (long)Math.Max(0, config.Economy.starting_gold) * Milli;
        }

        public void AssignMapRole(int hero, ArenaRole role)
        {
            if(frozen || lastIncomeTick!=0 || !wallets[hero].Open)throw new InvalidOperationException("Assign roles before first tick.");
            wallets[hero].Position=role;
            mapRolesEnabled=config.Economy.map_role_economy;
        }
        internal void Freeze()=>frozen=true;
        public int TotalGold(int hero)=>(int)(wallets[hero].EarnedMilli/Milli);
        public int JungleStacks(int hero)=>wallets[hero].JungleStacks;
        public float JungleAdaptiveAttack(int hero)=>wallets[hero].Role is "tank" or "support"?0f:
            wallets[hero].JungleStacks*config.Economy.jungle_stack_attack;
        internal void CreditJungleStack(int hero)
        {
            var w=wallets[hero];
            if(!frozen&&mapRolesEnabled&&w.Position==ArenaRole.Jungle)
                w.JungleStacks=Math.Min(Math.Max(0,config.Economy.jungle_max_stacks),w.JungleStacks+1);
        }
        private void AddGold(Wallet w,long amount)
        {
            if(frozen||amount<=0)return;
            w.GoldMilli+=amount;w.EarnedMilli+=amount;
        }
        public int Gold(int hero) => (int)(wallets[hero].GoldMilli / Milli);
        public double Xp(int hero) => wallets[hero].Xp;
        public int Level(int hero) => wallets[hero].Level;
        public uint LevelUpTick(int hero) => wallets[hero].LevelUpTick;
        public double XpForLevel(int level) => level <= 1 ? 0.0 :
            level <= maxLevel ? config.Progression.xp_to_level[level - 1] : double.PositiveInfinity;
        public int EquipmentAt(int hero, int slot) => slot >= 0 && slot < wallets[hero].OwnedCount ? wallets[hero].Owned[slot] : 0;
        public Bonuses Bonus(int hero)
        {
            var w=wallets[hero];var b=w.Gear;
            bool tank=w.Role=="tank"||w.Role=="support";
            return new Bonuses(b.AttackDamage+JungleAdaptiveAttack(hero),
                b.Hp+(tank?w.JungleStacks*config.Economy.jungle_stack_hp:0),b.MoveSpeed,b.CooldownReduction);
        }
        public float CooldownFactor(int hero) => 1f - Math.Clamp(Bonus(hero).CooldownReduction, 0f, 1f);
        public float MaxHealth(int hero, float baseHp) => baseHp *
            (1f + (Level(hero) - 1) * config.Progression.hp_per_level_frac) + Bonus(hero).Hp;
        public float DamageFactor(int hero) => 1f + (Level(hero) - 1) * config.Progression.damage_per_level_frac;
        public float RespawnSeconds(int hero, uint tick)
        {
            float seconds=config.Progression.respawn_base_sec+config.Progression.respawn_per_level_sec*(Level(hero)-1)
                +config.Progression.respawn_per_minute_sec*tick/MatchMotion.TickRate/60f;
            if(mapRolesEnabled&&tick/((float)MatchMotion.TickRate)<config.Economy.early_respawn_until_sec)
                seconds*=Math.Clamp(config.Economy.early_respawn_multiplier,.5f,1f);
            return Math.Clamp(seconds,1f,Math.Max(1f,config.Progression.respawn_max_sec));
        }

        // Use the two phases separately when sim ordering matters: income before actions, XP after deaths.
        public void Advance(uint tick) { AdvanceIncome(tick); AdvanceTrickle(tick); }

        public void AdvanceIncome(uint tick)
        {
            if (frozen || tick <= lastIncomeTick) return;
            long delta = tick * rateMilli / MatchMotion.TickRate - lastIncomeTick * rateMilli / MatchMotion.TickRate;
            lastIncomeTick = tick;
            if (!Enabled || delta == 0) return;
            foreach (Wallet w in wallets) if (w.Open) AddGold(w,delta);
        }

        public void AdvanceTrickle(uint tick)
        {
            if (frozen || tick <= lastXpTick) return;
            var seconds = tick / MatchMotion.TickRate - lastXpTick / MatchMotion.TickRate;
            lastXpTick = tick;
            if (seconds == 0 || config.Progression.xp_trickle_per_sec <= 0) return;
            for (int i = 0; i < wallets.Length; i++)
                GrantXp(i, config.Progression.xp_trickle_per_sec * seconds);
        }

        public void GrantGold(int hero, GoldReward reward, float multiplier = 1f)
        {
            var w = wallets[hero];
            if (frozen || !Enabled || !w.Open) return;
            var e = config.Economy;
            int amount = reward switch
            {
                GoldReward.Creep => e.creep_last_hit_gold, GoldReward.Hero => e.hero_kill_gold,
                GoldReward.Tower => e.tower_team_gold, GoldReward.Camp => e.camp_last_hit_gold,
                GoldReward.RiverSpirit => e.river_spirit_team_gold, GoldReward.Guardian => e.strazh_team_gold,
                _ => 0
            };
            if(!(multiplier>0f&&multiplier<=64f))return;
            AddGold(w,(long)Math.Round((double)Math.Max(0,amount)*Milli*multiplier,MidpointRounding.AwayFromZero));
        }

        // Report the wallet credit in the same fixed-point units used for settlement.
        internal long GrantMapGold(int hero,float amount)
        {
            var w=wallets[hero];
            if(frozen || !Enabled || !w.Open || !(amount>0f && amount<=20000f)) return 0;
            long credit=(long)Math.Round((double)amount*Milli,MidpointRounding.AwayFromZero);
            AddGold(w,credit);
            return credit;
        }

        public void GrantXp(int hero, double amount)
        {
            var w = wallets[hero];
            if (frozen || !w.Open || !(amount > 0.0) || double.IsInfinity(amount)) return;
            w.Xp += amount;
            int before = w.Level;
            while (w.Level < maxLevel && w.Xp >= XpForLevel(w.Level + 1)) w.Level++;
            if (w.Level != before) w.LevelUpTick = Math.Max(lastXpTick, lastIncomeTick);
        }

        public void GrantXp(int hero, XpReward reward) => GrantXp(hero, reward switch
        {
            XpReward.Tower => config.Progression.xp_tower_team, XpReward.Camp => config.Progression.xp_camp,
            XpReward.Guardian => config.Progression.xp_strazh_team, _ => 0.0
        });

        internal void GrantCampXp(int hero,float multiplier)=>GrantXp(hero,config.Progression.xp_camp*multiplier);
        internal void GrantSoloCreepXp(int hero,float multiplier)=>GrantXp(hero,config.Progression.xp_creep*multiplier);

        public void GrantCreepXp(IReadOnlyList<int> nearbyIndices, float multiplier = 1f)
        {
            int n = nearbyIndices.Count;
            if (n == 0) return;
            var p = config.Progression;
            double each = p.xp_creep * multiplier * (1.0 + p.xp_share_bonus * (n - 1)) / n;
            for (int i = 0; i < n; i++) GrantXp(nearbyIndices[i], each);
        }

        public void MarkDeath(int victim) { if(!frozen)wallets[victim].Streak=0; }
        public bool Wanted(int hero) => config.Bounty is BountyRules rules && wallets[hero].Streak >= rules.wanted_streak;

        public void GrantHeroKill(int killer, int victim, IEnumerable<int>? helpers = null, float multiplier = 1f)
        {
            if(frozen||(uint)killer>=(uint)wallets.Length||(uint)victim>=(uint)wallets.Length||killer==victim||
                !wallets[killer].Open||!wallets[victim].Open||
                (wallets[killer].Team>=0&&wallets[killer].Team==wallets[victim].Team))return;
            var p = config.Progression;
            int victimLevel = Level(victim), killerLevel = Level(killer);
            var team = wallets[killer].Team;
            if (config.Bounty is BountyRules b)
            {
                if (Wanted(victim)) multiplier *= Math.Min(b.max_multiplier,
                    1f + b.extra_per_kill * (wallets[victim].Streak - b.bonus_above_kills));
                if (team == 0 || team == 1)
                {
                    int gap = 0;
                    foreach (var w in wallets)
                        if (w.Open && w.Team >= 0) gap += w.Team == team ? -w.Level : w.Level;
                    if (gap >= b.comeback_level_gap) multiplier *= 1f + b.comeback_bonus;
                }
            }

            bool victimWanted=Wanted(victim);int victimStreak=wallets[victim].Streak;
            wallets[killer].Streak++;
            MarkDeath(victim);
            float goldFactor=1f;
            if(mapRolesEnabled)
            {
                var e=config.Economy;
                long own=0,enemy=0;
                foreach(var w in wallets)if(w.Open&&w.Team>=0)
                    {if(w.Team==team)own+=w.EarnedMilli;else enemy+=w.EarnedMilli;}
                // Stronger comeback only for a material gold deficit;
                // streak portion is bounded separately.
                if(config.Bounty is BountyRules br&&victimWanted)
                    goldFactor+=Math.Max(0,br.extra_per_kill*(victimStreak-br.bonus_above_kills))*.5f;
                if(enemy>0&&(enemy-own)/(double)enemy>=e.bounty_comeback_gold_gap)goldFactor+=e.bounty_comeback_gold_bonus;
                goldFactor=Math.Clamp(goldFactor,1f,Math.Max(1f,e.bounty_gold_max));
                CreditJungleStack(killer);
            }
            GrantGold(killer, GoldReward.Hero,goldFactor);
            double bounty = (p.xp_hero_base + p.xp_hero_per_level * (victimLevel - 1)) *
                (1.0 + p.xp_comeback_per_level * Math.Max(0, victimLevel - killerLevel)) * multiplier;
            GrantXp(killer, bounty);
            if (helpers == null) return;
            var unique=new HashSet<int>();
            foreach(int helper in helpers)
                if((uint)helper<(uint)wallets.Length&&helper!=killer&&helper!=victim&&wallets[helper].Open&&
                    (team<0||wallets[helper].Team==team))unique.Add(helper);
            foreach(int helper in unique)
            {
                GrantXp(helper,bounty*p.xp_assist_frac);
                if(mapRolesEnabled)
                {
                    GrantGold(helper,GoldReward.Hero,goldFactor*config.Economy.assist_gold_fraction/unique.Count);
                    CreditJungleStack(helper);
                }
            }
        }

        public int BotItem(int hero)
        {
            var w = wallets[hero];
            var plan = config.Items.bot_plans.ForRole(w.Role);
            int next = w.OwnedCount;
            return Enabled && w.Open && next < SlotCount && next < plan.Length ? plan[next] : 0;
        }

        public bool ShopAvailable(int hero, bool alive, Vector2 position, Vector2 ownCore, float radius, bool ended = false) =>
            Enabled && !frozen && wallets[hero].Open && alive && !ended && radius >= 0f &&
            Vector2.DistanceSquared(position, ownCore) <= radius * radius;

        public bool CanPurchase(int hero, int itemId)
        {
            var w = wallets[hero];
            if (frozen || !Enabled || !w.Open || !catalog.TryGetValue(itemId, out var item) ||
                w.OwnedCount >= SlotCount || w.GoldMilli < (long)item.price * Milli) return false;
            if (!config.Economy.allow_duplicates)
                for (int i = 0; i < w.OwnedCount; i++) if (w.Owned[i] == itemId) return false;
            return true;
        }

        public bool TryBuy(int hero, int itemId, bool alive, Vector2 position, Vector2 ownCore, float radius, bool ended = false)
        {
            if (!ShopAvailable(hero, alive, position, ownCore, radius, ended) || !CanPurchase(hero, itemId))
                return false;
            var item = catalog[itemId];
            var w = wallets[hero];
            w.GoldMilli -= (long)item.price * Milli;
            w.Owned[w.OwnedCount++] = itemId;
            var gear = w.Gear;
            w.Gear = new Bonuses(gear.AttackDamage + item.attack_damage, gear.Hp + item.hp,
                gear.MoveSpeed + item.move_speed, gear.CooldownReduction + item.cooldown_reduction);
            return true;
        }
    }
}
