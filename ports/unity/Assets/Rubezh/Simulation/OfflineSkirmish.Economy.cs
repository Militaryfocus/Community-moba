#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        public MatchEconomy? Economy { get; private set; }
        public SkillUpgradeState? Upgrades { get; private set; }
        private string[]? economyRoles;
        private float[]? effectiveMaxHp;
        private Vector2 economyRedCore;
        private float economyFountainRadius;
        private readonly List<int> creepXpRecipients = new List<int>(MatchMotion.TeamSize);

        public void ConfigureEconomy(MatchEconomy.Config config, IReadOnlyDictionary<int, string> rolesByHeroId,
            float coreZ, float fountainRadius, SkillUpgradeState.Rules? upgrades = null, uint seed = 0, float coreX = 0f)
        {
            if (TickIndex != 0 || Economy != null) throw new InvalidOperationException("Set up economy once before the match.");
            economyRedCore = new Vector2(coreX, coreZ);
            economyFountainRadius = fountainRadius;
            Economy = new MatchEconomy(config, PlayerCount);
            Upgrades = upgrades == null ? null : new SkillUpgradeState(upgrades, PlayerCount, seed);
            economyRoles = new string[PlayerCount];
            effectiveMaxHp = new float[PlayerCount];
            for (int i = 0; i < PlayerCount; i++)
            {
                var hero = motion.HeroAt(i).Spec;
                economyRoles[i] = rolesByHeroId.TryGetValue(hero.Id, out var role) ? role : "";
                Economy.Open(i, economyRoles[i], hero.Team);
                effectiveMaxHp[i] = hero.MaxHealth;
            }
        }

        public float MaxHealth(int index) => effectiveMaxHp?[index] ?? motion.HeroAt(index).Spec.MaxHealth;
        public float LevelPower(int index) => Economy?.DamageFactor(index) ?? 1f;
        public float MoveSpeedBonus(int index) => Economy?.Bonus(index).MoveSpeed ?? 0f;
        public float AttackDamageBonus(int index) => (Economy?.Bonus(index).AttackDamage??0f)+(Neutrals?.TurtleAdaptiveAttack(this,index)??0f);
        internal float SkillDamagePower(int index)=>LevelPower(index)*(1f+Math.Min(.5f,
            (Neutrals?.TurtleAdaptiveAttack(this,index)??0f)/Math.Max(1f,attacks[index].Damage)));
        public float ItemCooldownFactor(int index) => Economy?.CooldownFactor(index) ?? 1f;
        public float SkillCooldownFactor(int index, int slot) => ItemCooldownFactor(index) * (Upgrades?.Cooldown(index, slot) ?? 1f) * (Neutrals?.PurpleCooldownFactor(index,TickIndex)??1f);
        public float SkillPowerFactor(int index, int slot, string skillNameKey) => Upgrades?.Power(index, slot, skillNameKey) ?? 1f;

        public bool ChooseUpgrade(int index, int level, SkillUpgradeState.Choice choice)
        {
            bool accepted=!Ended&&Upgrades?.Choose(index,level,choice,TickIndex)==true;
            if(accepted)RecordLocalReplayAction(ReplayActionKind.Upgrade,index,level,(int)choice);
            return accepted;
        }

        private Vector2 EconomyCore(int team) => (team == 0 ? -1f : 1f) * economyRedCore;

        public bool CanShop(int index)
        {
            var h = motion.HeroAt(index);
            return Economy?.ShopAvailable(index, hp[index] > 0f, h.Position, EconomyCore(h.Spec.Team),
                economyFountainRadius, Ended) == true;
        }

        public bool TryBuyItem(int index, int item)
        {
            var h = motion.HeroAt(index);
            if (Economy?.TryBuy(index, item, hp[index] > 0f, h.Position, EconomyCore(h.Spec.Team),
                economyFountainRadius, Ended) != true) return false;
            SyncEconomyHealth(index);
            RecordLocalReplayAction(ReplayActionKind.Buy,index,item);
            return true;
        }

        private void SyncEconomyHealth(int index)
        {
            if (Economy == null || effectiveMaxHp == null) return;
            float prior = effectiveMaxHp[index], next = Economy.MaxHealth(index, motion.HeroAt(index).Spec.MaxHealth);
            effectiveMaxHp[index] = next;
            if (hp[index] > 0f && next != prior) hp[index] = Math.Min(next, hp[index] + next - prior);
        }

        private void BeginEconomyTick(uint tick)
        {
            Economy?.AdvanceIncome(tick);
            if (Economy?.Enabled != true) return;
            for (int i = 0; i < PlayerCount; i++)
            {
                if (!BotScrimmage && i == humanIndex) continue;
                int item = Economy.BotItem(i);
                if (item != 0) TryBuyItem(i, item);
            }
        }

        private void EndEconomyTick(uint tick)
        {
            if (Economy == null) return;
            Economy.AdvanceTrickle(tick);
            for (int i = 0; i < PlayerCount; i++)
            {
                SyncEconomyHealth(i);
                Upgrades?.Advance(i, Economy.Level(i), tick, economyRoles![i], BotScrimmage || i != humanIndex);
            }
        }

        // Death callbacks are driven by simulation events, not by presentation.
        internal void CreditEconomyKill(int killer, int victim, IReadOnlyList<int>? assists = null)
        {
            if (Economy == null) return;
            if (killer < 0) { Economy.MarkDeath(victim); return; }
            Economy.GrantHeroKill(killer, victim, assists);
            SyncEconomyHealth(killer);
            if (assists != null)
                for (int i = 0; i < assists.Count; i++) SyncEconomyHealth(assists[i]);
        }

        // XP is shared in range. Three-route waves grant a smaller nearby
        // gold pool even without a last hit, with a separate finisher bonus;
        // legacy fixtures keep the original last-hit-only behavior.
        internal void CreditEconomyCreep(int team, Vector2 position, int finisher = -1, float xpMultiplier = 1f,float goldMultiplier = 1f,
            float nearbyGoldFraction=0f,float shareBonus=0f)
        {
            if (Economy == null) return;
            float radiusSq = Economy.XpShareRadius * Economy.XpShareRadius;
            creepXpRecipients.Clear();
            for (int i = 0; i < PlayerCount; i++)
            {
                var h = motion.HeroAt(i);
                if (hp[i] > 0f && h.Spec.Team != team && Vector2.DistanceSquared(h.Position, position) <= radiusSq)
                    creepXpRecipients.Add(i);
            }
            Economy.GrantCreepXp(creepXpRecipients, xpMultiplier);
            foreach (int i in creepXpRecipients) SyncEconomyHealth(i);
            bool validFinisher=finisher>=0&&finisher<PlayerCount&&motion.HeroAt(finisher).Spec.Team!=team;
            if(nearbyGoldFraction>0f)
            {
                bool nearFinisher=validFinisher&&creepXpRecipients.Contains(finisher);
                int count=creepXpRecipients.Count;
                if(count>0)
                {
                    float each=goldMultiplier*nearbyGoldFraction*(1f+shareBonus*(count-1))/count;
                    foreach(int i in creepXpRecipients)Economy.GrantGold(i,MatchEconomy.GoldReward.Creep,each);
                }
                if(validFinisher)
                    Economy.GrantGold(finisher,MatchEconomy.GoldReward.Creep,
                        goldMultiplier*(nearFinisher?1f-nearbyGoldFraction:1f));
            }
            else if(validFinisher)
                Economy.GrantGold(finisher,MatchEconomy.GoldReward.Creep,goldMultiplier);
        }

        internal void CreditEconomyCamp(int killer)
        {
            if (Economy == null || killer < 0) return;
            Economy.GrantGold(killer, MatchEconomy.GoldReward.Camp);
            Economy.GrantXp(killer, MatchEconomy.XpReward.Camp);
            SyncEconomyHealth(killer);
        }

        internal void CreditEconomyTower(int team) => CreditEconomyTeam(team, MatchEconomy.GoldReward.Tower, MatchEconomy.XpReward.Tower);
        internal void CreditEconomyGuardian(int team) => CreditEconomyTeam(team, MatchEconomy.GoldReward.Guardian, MatchEconomy.XpReward.Guardian);

        private void CreditEconomyTeam(int team, MatchEconomy.GoldReward gold, MatchEconomy.XpReward xp)
        {
            if (Economy == null) return;
            for (int i = 0; i < PlayerCount; i++)
            {
                if (motion.HeroAt(i).Spec.Team != team) continue;
                Economy.GrantGold(i, gold);
                Economy.GrantXp(i, xp);
                SyncEconomyHealth(i);
            }
        }

        internal void CreditEconomyRiver(int team, float xp)
        {
            if (Economy == null) return;
            for (int i = 0; i < PlayerCount; i++)
            {
                if (motion.HeroAt(i).Spec.Team != team) continue;
                Economy.GrantGold(i, MatchEconomy.GoldReward.RiverSpirit);
                if (hp[i] <= 0f) continue;
                Economy.GrantXp(i, xp);
                SyncEconomyHealth(i);
            }
        }
    }
}
