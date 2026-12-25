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
        private readonly List<int> independentRecipients = new List<int>(MatchMotion.TeamSize);
        private uint[,]? roamDamageReady,roamRevealReady;
        private bool[,]? roamSawBefore;
        private void ConfigureRoleIncome()
        {
            if(Economy?.MapRolesEnabled!=true)return;
            roamDamageReady=new uint[PlayerCount,PlayerCount];roamRevealReady=new uint[PlayerCount,PlayerCount];
            roamSawBefore=new bool[PlayerCount,PlayerCount];
        }
        private void CreditRoamDamage(int source,int target)
        {
            if(roamDamageReady==null||PositionRole(source)!=ArenaRole.Roam||TickIndex<roamDamageReady[source,target])return;
            var r=Economy!.RoleRules;
            roamDamageReady[source,target]=TickIndex+Math.Max(1u,SkillTiming.Ticks(r.roam_damage_interval_sec));
            Economy.GrantMapGold(source,r.roam_damage_gold);Economy.GrantXp(source,r.roam_damage_xp);
            SyncEconomyHealth(source);
        }
        // Sample only once per second, based on the canonical sight rules,
        // never grant scouting income for targets already detected by others.
        private void CreditRoamVision()
        {
            if(roamSawBefore==null||!UsesTeamVision||TickIndex%MatchMotion.TickRate!=0)return;
            var r=Economy!.RoleRules;
            for(int i=0;i<PlayerCount;i++)
            {
                if(PositionRole(i)!=ArenaRole.Roam)continue;
                int team=motion.HeroAt(i).Spec.Team;
                for(int target=0;target<PlayerCount;target++)
                {
                    if(motion.HeroAt(target).Spec.Team==team)continue;
                    bool now=hp[target]>0f&&CanSeeHero(team,target);
                    bool revealed=hp[i]>0f&&now&&!roamSawBefore[i,target]&&TickIndex>=roamRevealReady![i,target]&&
                        RoamerSoleVisionSource(i,target);
                    roamSawBefore[i,target]=now;
                    if(!revealed)continue;
                    roamRevealReady![i,target]=TickIndex+Math.Max(1u,SkillTiming.Ticks(r.roam_reveal_interval_sec));
                    Economy.GrantMapGold(i,r.roam_reveal_gold);Economy.GrantXp(i,r.roam_reveal_xp);
                    SyncEconomyHealth(i);
                }
            }
        }

        public void ConfigureEconomy(MatchEconomy.Config config, IReadOnlyDictionary<int, string> rolesByHeroId,
            float coreZ, float fountainRadius, SkillUpgradeState.Rules? upgrades = null, uint seed = 0, float coreX = 0f)
        {
            if (TickIndex != 0 || Economy != null) throw new InvalidOperationException("Set up economy once before the match.");
            combatOrderSalt=seed;
            economyRedCore = new Vector2(coreX,coreZ);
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
            ((Neutrals?.TurtleAdaptiveAttack(this,index)??0f)+(Economy?.JungleAdaptiveAttack(index)??0f))/Math.Max(1f,attacks[index].Damage)));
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
            bool validFinisher=finisher>=0&&finisher<PlayerCount&&motion.HeroAt(finisher).Spec.Team!=team;
            if(Economy.MapRolesEnabled)
            {
                var r=Economy.RoleRules;
                bool earlyJungle=TickIndex<r.jungle_lane_window_sec*MatchMotion.TickRate;
                bool hasLaner=creepXpRecipients.Exists(i=>PositionRole(i) is not (ArenaRole.Jungle or ArenaRole.Roam));
                int originalCount=creepXpRecipients.Count;
                independentRecipients.Clear();
                for(int n=creepXpRecipients.Count-1;n>=0;n--)
                {
                    int i=creepXpRecipients[n];var role=PositionRole(i);
                    if(role==ArenaRole.Roam||(earlyJungle&&role==ArenaRole.Jungle))
                    {
                        creepXpRecipients.RemoveAt(n);independentRecipients.Add(i);
                    }
                }
                // Independent Roam income never dilutes the owner's pool.
                foreach(int i in independentRecipients)
                {
                    float f=PositionRole(i)==ArenaRole.Roam?
                        (originalCount>1?r.roam_shared_fraction:TickIndex<r.roam_solo_window_sec*MatchMotion.TickRate?r.roam_solo_fraction:1f):
                        (hasLaner?0f:r.jungle_solo_lane_fraction);
                    Economy.GrantSoloCreepXp(i,xpMultiplier*f);
                    Economy.GrantGold(i,MatchEconomy.GoldReward.Creep,goldMultiplier*f);
                    SyncEconomyHealth(i);
                }
                if(validFinisher&&independentRecipients.Contains(finisher))
                {
                    // A reduced-role last hit cannot steal the laner's bonus.
                    if(creepXpRecipients.Count>0)
                    {
                        finisher=creepXpRecipients[0];
                        foreach(int j in creepXpRecipients)
                            if(Vector2.DistanceSquared(motion.HeroAt(j).Position,position)<
                                Vector2.DistanceSquared(motion.HeroAt(finisher).Position,position))finisher=j;
                    }
                    else validFinisher=false;
                }
                else if(validFinisher&&(PositionRole(finisher)==ArenaRole.Roam||
                    (earlyJungle&&PositionRole(finisher)==ArenaRole.Jungle)))
                {
                    // Remote finishing skills are real last hits, but their
                    // role multiplier still applies before the lane pool.
                    float f=PositionRole(finisher)==ArenaRole.Roam?
                        (originalCount>0?r.roam_shared_fraction:TickIndex<r.roam_solo_window_sec*MatchMotion.TickRate?r.roam_solo_fraction:1f):
                        (hasLaner?0f:r.jungle_solo_lane_fraction);
                    Economy.GrantGold(finisher,MatchEconomy.GoldReward.Creep,goldMultiplier*f);
                    if(creepXpRecipients.Count>0)finisher=creepXpRecipients[0];else validFinisher=false;
                }
            }
            Economy.GrantCreepXp(creepXpRecipients, xpMultiplier);
            foreach (int i in creepXpRecipients) SyncEconomyHealth(i);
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

        internal void CreditEconomyCamp(int killer,Vector2 position=default)
        {
            if(Economy==null||killer<0)return;
            int owner=killer;
            if(Economy.MapRolesEnabled)
            {
                int team=motion.HeroAt(killer).Spec.Team,roam=-1,other=-1;
                float dist=Economy.XpShareRadius*Economy.XpShareRadius,best=dist;
                for(int i=0;i<PlayerCount;i++)
                {
                    var h=motion.HeroAt(i);
                    if(hp[i]<=0f||h.Spec.Team!=team)continue;
                    float d=Vector2.DistanceSquared(h.Position,position);
                    if(d>dist)continue;
                    if(PositionRole(i)==ArenaRole.Roam)roam=i;
                    else if(d<=best){other=i;best=d;}
                }
                if(PositionRole(killer)==ArenaRole.Roam)
                {
                    roam=killer;
                    if(other>=0)owner=other;
                }
                if(roam>=0)
                {
                    var r=Economy.RoleRules;
                    float f=owner!=roam?r.roam_shared_fraction:
                        TickIndex<r.roam_solo_window_sec*MatchMotion.TickRate?r.roam_solo_fraction:1f;
                    Economy.GrantGold(roam,MatchEconomy.GoldReward.Camp,f);
                    Economy.GrantCampXp(roam,f);SyncEconomyHealth(roam);
                    if(owner==roam)return;
                }
            }
            Economy.GrantGold(owner,MatchEconomy.GoldReward.Camp);
            Economy.GrantXp(owner,MatchEconomy.XpReward.Camp);
            Economy.CreditJungleStack(killer);
            SyncEconomyHealth(owner);
        }

        internal void CreditJungleObjective(int hero)
        {Economy?.CreditJungleStack(hero);SyncEconomyHealth(hero);}
        internal void CreditJungleObjectiveById(int heroId)
        {for(int i=0;i<PlayerCount;i++)if(motion.HeroAt(i).Spec.Id==heroId){CreditJungleObjective(i);return;}}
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
