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
            public bool enabled, allow_duplicates, equipment_v2, reforge, adaptive_shop;
            public string hero_traits = "";
            public HeroPassives? hero_passives;
            public float strizh_outer_fraction = 1f;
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
            public float roam_escort_xp_per_sec, roam_escort_until_sec;
            public float roam_damage_gold, roam_damage_xp, roam_damage_interval_sec, roam_reveal_gold, roam_reveal_xp, roam_reveal_interval_sec;
            public float bounty_comeback_gold_gap, bounty_comeback_gold_bonus, bounty_gold_max;
        }

        // Optional for the pre-trait economy schema. A present block must
        // describe a complete, finite profile before any seats are opened.
        [Serializable] public sealed class HeroPassives
        {
            public int iskra_hits, lada_stack_limit, veya_stack_limit, asteria_hits;
            public float mgla_opener_multiplier, iskra_window_sec, iskra_discharge_multiplier,
                omela_trap_fraction, strizh_reposition_m, strizh_window_sec, strizh_shot_multiplier,
                lada_window_sec, lada_damage_per_stack, gorn_radius_m, gorn_hammer_multiplier,
                tikhon_rescue_sec, veya_window_sec, veya_speed_per_stack, klin_health_fraction,
                klin_damage_multiplier, asteria_window_sec, asteria_haste_sec, asteria_speed_multiplier;

            internal void Validate()
            {
                bool Count(int n)=>n>=1&&n<=100;
                bool Period(float sec)=>sec>=1f/MatchMotion.TickRate&&sec<=120f;
                bool Radius(float m)=>m>0f&&m<=100f;
                bool Fraction(float n)=>n>0f&&n<=1f;
                bool Multiplier(float n)=>n>=1f&&n<=3f;
                if(!Multiplier(mgla_opener_multiplier)||
                    !Count(iskra_hits)||!Period(iskra_window_sec)||!Multiplier(iskra_discharge_multiplier)||
                    !Fraction(omela_trap_fraction)||
                    !Radius(strizh_reposition_m)||!Period(strizh_window_sec)||!Multiplier(strizh_shot_multiplier)||
                    !Count(lada_stack_limit)||!Period(lada_window_sec)||!Fraction(lada_damage_per_stack)||
                    !Radius(gorn_radius_m)||!Multiplier(gorn_hammer_multiplier)||!Period(tikhon_rescue_sec)||
                    !Count(veya_stack_limit)||!Period(veya_window_sec)||!Fraction(veya_speed_per_stack)||
                    !Fraction(klin_health_fraction)||!Multiplier(klin_damage_multiplier)||
                    !Count(asteria_hits)||!Period(asteria_window_sec)||!Period(asteria_haste_sec)||!Multiplier(asteria_speed_multiplier))
                    throw new ArgumentException("Invalid or incomplete hero_passives configuration.");
            }
        }

        [Serializable] public sealed class HeroGrowth
        {
            public string id = "";
            public float hp_per_level_frac, attack_per_level_frac;
            public float armor, armor_per_level, magic_resist, magic_resist_per_level;

            // Add innate defense after resolving the strongest unique item effect.
            // Penetration applies to the combined stat in Effects.Taken.
            internal Effects WithDefense(Effects gear, int level)
            {
                gear.armor += armor + (level - 1) * armor_per_level;
                gear.magic_resist += magic_resist + (level - 1) * magic_resist_per_level;
                return gear;
            }
        }

        [Serializable] public sealed class ProgressionRules
        {
            public int MaxLevel => Math.Clamp(max_level, 1, Math.Max(1, xp_to_level.Length));
            public HeroGrowth[] hero_growth = Array.Empty<HeroGrowth>();
            internal HeroGrowth? Profile(string id)
            {
                // Older data and fixtures without a kit use the common curve.
                if (hero_growth != null && !string.IsNullOrEmpty(id))
                    foreach (var row in hero_growth) if (row.id == id) return row;
                return null;
            }
            public float HealthAt(float hp, int level, HeroGrowth? profile = null) =>
                hp * (1f + (level - 1) * (profile?.hp_per_level_frac ?? hp_per_level_frac));
            public float AttackAt(int level, HeroGrowth? profile) =>
                1f + (level - 1) * (profile?.attack_per_level_frac ?? damage_per_level_frac);
            // Healing, shields and abilities retain their own progression.
            public float DamageAt(int level) => 1f + (level - 1) * damage_per_level_frac;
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
            public Effects effect;
            public int reforge_cost;
        }

        // These are unique item passives. Base stats can stack when repeats are
        // enabled. Each unique passive applies once, at its highest owned rank.
        [Serializable] public struct Effects
        {
            public float attack_speed, crit, life_steal, magic_power, armor, magic_resist,
                flat_pierce, percent_pierce, anti_heal, anti_heal_sec, tenacity, shield_break, burst_resist;
            public void Include(Effects e, bool upgraded)
            {
                float rank = upgraded ? 2f : 1f;
                attack_speed=Math.Max(attack_speed,e.attack_speed*rank);
                crit=Math.Max(crit,e.crit*rank);
                life_steal=Math.Max(life_steal,e.life_steal*rank);
                magic_power=Math.Max(magic_power,e.magic_power*rank);
                armor=Math.Max(armor,e.armor*rank);
                magic_resist=Math.Max(magic_resist,e.magic_resist*rank);
                flat_pierce=Math.Max(flat_pierce,e.flat_pierce*rank);
                percent_pierce=Math.Max(percent_pierce,e.percent_pierce*rank);
                anti_heal=Math.Max(anti_heal,e.anti_heal*rank);
                anti_heal_sec=Math.Max(anti_heal_sec,e.anti_heal_sec);
                tenacity=Math.Max(tenacity,e.tenacity*rank);
                shield_break=Math.Max(shield_break,e.shield_break*rank);
                burst_resist=Math.Max(burst_resist,e.burst_resist*rank);
            }
            public float Taken(float raw, float maxHealth, bool magic, Effects source)
            {
                float defense = magic ? magic_resist : armor;
                defense = Math.Clamp(defense * (1f-Math.Clamp(source.percent_pierce,0f,1f)) - source.flat_pierce,0f,300f);
                float factor = 100f/(100f+defense);
                if(raw>=maxHealth*.1f)factor*=1f-Math.Clamp(burst_resist,0f,.5f);
                return Math.Max(0f,raw*factor);
            }
        }
        public enum Refusal { None, Closed, Unknown, Gold, Duplicate, Full, Recipe, Reforged }
        public enum PurchaseReason { Plan, VisibleHealing, VisibleMagic, VisibleAttack, Upgrade, Manual }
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
            public Plans bot_plans = new Plans(), plans_v2 = new Plans();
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
            public readonly int[] Owned;
            public Effects Effects;
            public HeroGrowth? Growth;
            public bool Reforged;
            public Wallet(int capacity) => Owned=new int[capacity];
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
            config.Economy.hero_passives?.Validate();
            this.config = config;
            SlotCount = Math.Clamp(config.Economy.item_slots, 0, 6);
            wallets = new Wallet[heroCount];
            for (int i = 0; i < heroCount; i++) wallets[i] = new Wallet(SlotCount);
            foreach (Item item in config.Items.items)
                if (item.id > 0 && item.id <= byte.MaxValue && item.price > 0) catalog[item.id] = item;
            Enabled = config.Economy.enabled && SlotCount > 0 && catalog.Count > 0;
            rateMilli = (long)Math.Round(Math.Max(0.0, config.Economy.passive_gold_per_sec) * Milli,
                MidpointRounding.AwayFromZero);
            maxLevel = config.Progression.MaxLevel;
        }

        public void Open(int hero, string role, int team = -1, string heroId = "")
        {
            var w = wallets[hero];
            if (w.Open || frozen) return;
            w.Growth = config.Progression.Profile(heroId);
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
        public float CooldownFactor(int hero) => 1f - Math.Clamp(Bonus(hero).CooldownReduction, 0f, NewGear ? .4f : 1f);
        public float MaxHealth(int hero, float baseHp) =>
            config.Progression.HealthAt(baseHp, Level(hero), wallets[hero].Growth) + Bonus(hero).Hp;
        public float AttackFactor(int hero) => config.Progression.AttackAt(Level(hero), wallets[hero].Growth);
        public float DamageFactor(int hero) => config.Progression.DamageAt(Level(hero));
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

        // Called once per full second for an escort within XP share range.
        // Never overtake the laner, cross level 2, or reduce anyone's rewards.
        internal void GrantEscortXp(int hero, double lanerXp, uint tick)
        {
            if (!MapRolesEnabled || wallets[hero].Position != ArenaRole.Roam || Level(hero) != 1 ||
                maxLevel < 2 || tick > RoleRules.roam_escort_until_sec * MatchMotion.TickRate) return;
            double gap = Math.Min(lanerXp, XpForLevel(2)) - Xp(hero);
            if (gap > 0) GrantXp(hero, Math.Min(gap, RoleRules.roam_escort_xp_per_sec));
        }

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

        // A reforge is an inventory replacement, never an extra slot. This
        // leaves original positive byte IDs untouched on the wire and tape.
        private const int ReforgeBit = 256;
        public static int BaseId(int id) => id & ~ReforgeBit;
        public static bool Upgraded(int id) => (id & ReforgeBit) != 0;
        public static int ReforgeId(int id) => id | ReforgeBit;
        public bool NewGear => config.Economy.equipment_v2;
        public bool CanReforge => NewGear && config.Economy.reforge;
        public int ReforgedItem(int hero)
        {
            var wallet=wallets[hero];
            if(wallet.Reforged)
                for(int slot=0;slot<wallet.OwnedCount;slot++)
                    if(Upgraded(wallet.Owned[slot]))return BaseId(wallet.Owned[slot]);
            return 0;
        }
        public Effects Traits(int hero) => wallets[hero].Effects;
        public Effects CombatTraits(int hero)
        {
            var w = wallets[hero];
            return w.Growth?.WithDefense(w.Effects, w.Level) ?? w.Effects;
        }
        public int OwnedCount(int hero) => wallets[hero].OwnedCount;
        public bool Owns(int hero,int id)
        {
            var w=wallets[hero];
            for(int i=0;i<w.OwnedCount;i++)if(BaseId(w.Owned[i])==id)return true;
            return false;
        }
        private int[] ClassPlan(string role)
        {
            var extended = config.Items.plans_v2.ForRole(role);
            return extended.Length > 0 && (SlotCount > 3 || NewGear)
                ? extended : config.Items.bot_plans.ForRole(role);
        }

        // The lobby gets an isolated, frozen inventory. Use the actual shop rules
        // for item caps, duplicates and unique effects, without playing a match.
        public static MatchEconomy ClassBuild(Config config, string role)
        {
            var preview = new MatchEconomy(config, 1);
            preview.Open(0, role);
            foreach (int id in preview.ClassPlan(role))
            {
                if (preview.OwnedCount(0) >= preview.SlotCount) break;
                if (Upgraded(id) || !preview.catalog.TryGetValue(id, out var item)) continue;
                preview.AddGold(preview.wallets[0], (long)item.price * Milli);
                preview.TryBuy(0, id, true, Vector2.Zero, Vector2.Zero, 0f);
            }
            preview.Freeze();
            return preview;
        }

        public int BotItem(int hero) => BotItem(hero,false,false,false,out _);
        public int BotItem(int hero, bool healer, bool mage, bool attacker,out PurchaseReason reason)
        {
            reason=PurchaseReason.Plan;
            var w=wallets[hero];
            if (!Enabled || !w.Open || frozen) return 0;
            if(CanReforge && w.OwnedCount>=3 && !w.Reforged)
            {
                // Enhance the first role item unless the visible threat
                // justifies enhancing a counter that is already equipped.
                int preferred=healer&&Owns(hero,6)?6:mage&&Owns(hero,2)?2:attacker&&Owns(hero,5)?5:w.Owned[0];
                if(catalog.TryGetValue(preferred,out var core)&&core.reforge_cost>0)
                {reason=PurchaseReason.Upgrade;return ReforgeId(preferred);}
            }
            if(w.OwnedCount>=SlotCount)return 0;
            if(config.Economy.adaptive_shop&&NewGear&&w.OwnedCount>0)
            {
                if(healer&&!Owns(hero,6)&&catalog.ContainsKey(6)){reason=PurchaseReason.VisibleHealing;return 6;}
                if(mage&&!Owns(hero,2)&&catalog.ContainsKey(2)){reason=PurchaseReason.VisibleMagic;return 2;}
                if(attacker&&!Owns(hero,5)&&catalog.ContainsKey(5)){reason=PurchaseReason.VisibleAttack;return 5;}
            }
            var plan = ClassPlan(w.Role);
            if(!config.Economy.adaptive_shop||!NewGear)
                return w.OwnedCount<plan.Length?plan[w.OwnedCount]:0;
            foreach(int id in plan)if(!Owns(hero,id))return id;
            return 0;
        }

        public bool ShopAvailable(int hero, bool alive, Vector2 position, Vector2 ownCore, float radius, bool ended = false) =>
            Enabled && !frozen && wallets[hero].Open && alive && !ended && radius >= 0f &&
            Vector2.DistanceSquared(position, ownCore) <= radius * radius;

        public Refusal Why(int hero,int itemId)
        {
            if(frozen||!Enabled||(uint)hero>=(uint)wallets.Length||!wallets[hero].Open)return Refusal.Closed;
            var w=wallets[hero];
            int id=BaseId(itemId);
            if(!catalog.TryGetValue(id,out var item))return Refusal.Unknown;
            if(Upgraded(itemId))
            {
                if(!CanReforge||item.reforge_cost<=0||w.OwnedCount<3||!Owns(hero,id))return Refusal.Recipe;
                if(w.Reforged)return Refusal.Reforged;
            }
            else
            {
                if(!config.Economy.allow_duplicates&&Owns(hero,id))return Refusal.Duplicate;
                if(w.OwnedCount>=SlotCount)return Refusal.Full;
            }
            long cost=Upgraded(itemId)?item.reforge_cost:item.price;
            return w.GoldMilli<cost*Milli?Refusal.Gold:Refusal.None;
        }
        public bool CanPurchase(int hero,int itemId)=>Why(hero,itemId)==Refusal.None;
        // Quote an action from the catalog without accepting it. In particular
        // the displayed price and the request refer to the same rank.
        internal (int Request, int Cost, int Missing, Refusal Reason) Offer(int hero, int id)
        {
            if ((uint)hero >= (uint)wallets.Length) return (0,0,0,Refusal.Closed);
            if (!catalog.TryGetValue(id,out var item)) return (0,0,0,Refusal.Unknown);
            var wallet=wallets[hero];
            bool upgrade=CanReforge && item.reforge_cost>0 && !wallet.Reforged &&
                wallet.OwnedCount>=3 && Owns(hero,id);
            int request=upgrade?ReforgeId(id):id;
            int cost=upgrade?item.reforge_cost:item.price;
            return (request,cost,Math.Max(0,cost-Gold(hero)),Why(hero,request));
        }
        public bool TryBuy(int hero, int itemId, bool alive, Vector2 position, Vector2 ownCore, float radius, bool ended = false)
        {
            if ((uint)hero>=(uint)wallets.Length||!ShopAvailable(hero, alive, position, ownCore, radius, ended) || !CanPurchase(hero, itemId))
                return false;
            var item = catalog[BaseId(itemId)];
            var w = wallets[hero];
            bool upgraded=Upgraded(itemId);
            if(upgraded)
            {
                int slot=Array.IndexOf(w.Owned,item.id);
                if(slot<0)return false;
                w.Owned[slot]=itemId;
                w.Reforged=true;
            }
            else w.Owned[w.OwnedCount++]=itemId;
            w.GoldMilli-=(long)(upgraded?item.reforge_cost:item.price)*Milli;
            var gear=w.Gear;
            // Refining doubles only the listed passive, never flat stats.
            if(!upgraded)w.Gear=new Bonuses(gear.AttackDamage+item.attack_damage,gear.Hp+item.hp,
                gear.MoveSpeed+item.move_speed,gear.CooldownReduction+item.cooldown_reduction);
            if(NewGear)w.Effects.Include(item.effect,upgraded);
            return true;
        }
    }
}
