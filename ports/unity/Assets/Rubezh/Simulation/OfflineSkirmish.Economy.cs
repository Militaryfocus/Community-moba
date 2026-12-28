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
        // Match-local state belongs to seats and survives a change of controller.
        // Only a successful primary basic or direct skill consumes a charge.
        private struct ProgressState
        {
            public int Stacks, Strikes, WardOwnerPlusOne, BarrierResult;
            public uint ActiveUntil, ProcUntil, WoundUntil, WardTick, BarrierUntil, BarrierNotice;
            public float AntiHeal, Prevented;
            public Vector2 StrikeAt, BarrierAt;
            public bool HasStrike;
        }
        private readonly ProgressState[] progress;
        private string HeroKey(int i)=>i>=0 && i<rosterKits.Length?rosterKits[i].Spec?.id??"":"";
        private MatchEconomy.HeroPassives? Passives=>Economy?.RoleRules.hero_passives;
        private bool Trait(int i)
        {
            if(Passives==null)return false;
            if(HeroKey(i) is "veya" or "klin" or "asteria")return true;
            var setting=Economy?.RoleRules.hero_traits;
            return !string.IsNullOrEmpty(setting)&&(setting=="all"||setting==HeroKey(i));
        }
        private bool Magical(int i)=>economyRoles!=null&&i>=0&&i<economyRoles.Length&&
            (economyRoles[i]=="mage"||economyRoles[i]=="support");
        private MatchEconomy.Effects Gear(int i)=>Economy!=null&&i>=0&&i<PlayerCount?Economy.Traits(i):default;
        private float VolleySpeed(int i)=>HeroKey(i)=="veya"&&TickIndex<progress[i].ActiveUntil&&Passives is {} rules
            ? progress[i].Stacks*rules.veya_speed_per_stack:0f;
        private float HealRate(int i)=>TickIndex<progress[i].WoundUntil?1f-progress[i].AntiHeal:1f;
        internal float StructurePower(int i,bool outer)
        {
            if(!outer||i<0||Economy==null||HeroKey(i)!="strizh")return 1f;
            float fraction=Economy.RoleRules.strizh_outer_fraction;
            return fraction>0f&&fraction<=1f?fraction:1f;
        }
        private float BasicPower(int i) => Economy?.AttackFactor(i) ?? 1f;
        public float BasicPreview(int i,float extraAttack=0f)=>
            (attacks[i].Damage+AttackDamageBonus(i)+extraAttack)*BasicPower(i)*KitBasicMultiplier(i);

        // Estimate a sustained siege over an entire basic-attack cycle. A
        // charged fourth strike is a one-off, not the next several attacks.
        internal float SustainedBasicDps(int i)
        {
            var enhance = i < rosterKits.Length ? rosterKits[i].Spec?.basic_enhance : null;
            float cycle = enhance != null && enhance.every > 0
                ? 1f + (enhance.mult - 1f) / enhance.every : 1f;
            return (attacks[i].Damage + AttackDamageBonus(i)) * BasicPower(i) * cycle *
                AttacksPerSecond(AttackInterval(i));
        }

        private void WriteProgressionState(System.IO.BinaryWriter w,int i)
        {
            var p=progress[i];
            w.Write(p.Stacks);w.Write(p.Strikes);w.Write(p.WardOwnerPlusOne);w.Write(p.BarrierResult);
            w.Write(p.ActiveUntil);w.Write(p.ProcUntil);w.Write(p.WoundUntil);w.Write(p.WardTick);
            w.Write(p.BarrierUntil);w.Write(p.BarrierNotice);w.Write(p.AntiHeal);w.Write(p.Prevented);
            w.Write(p.StrikeAt.X);w.Write(p.StrikeAt.Y);w.Write(p.BarrierAt.X);w.Write(p.BarrierAt.Y);w.Write(p.HasStrike);
            if(i<rosterKits.Length){w.Write(rosterKits[i].Landed);w.Write(rosterKits[i].PassiveReady);}
        }
        public (int Count,float Remaining,int Barrier,bool Guard,float Prevented,bool Triggered,bool Experimental) TraitView(int i)
        {
            var p=progress[i];
            int stacks=TickIndex<p.ActiveUntil?p.Stacks:0;
            uint until=p.ActiveUntil;
            if(HeroKey(i)=="ratibor"){stacks=rosterKits[i].Landed;until=rosterKits[i].PassiveReady;}
            if(HeroKey(i)=="omela")
            {
                until=0;
                foreach(var z in kitZones)if(z.Owner==i&&z.Armed(TickIndex))until=Math.Max(until,z.TrapExpiresAt);
            }
            if(HeroKey(i)=="gorn")until=p.BarrierUntil;
            float left=(Math.Max(until,TickIndex)-TickIndex)/(float)MatchMotion.TickRate;
            return (stacks,left,TickIndex<p.BarrierNotice?p.BarrierResult:0,TeamGuardActive(i),p.Prevented,TickIndex<p.ProcUntil,Trait(i));
        }
        private void FlashTrait(int i)
        {
            progress[i].ProcUntil=TickIndex+MatchMotion.TickRate;
            if(heroAudit!=null)heroAudit[i].TraitProcs++;
        }
        private void BarrierPlaced(int i, Vector2 center, KitSkill skill,bool placed)
        {
            ref var p=ref progress[i];
            p.BarrierResult=placed?1:-1;p.BarrierNotice=TickIndex+2*MatchMotion.TickRate;
            if(placed){p.BarrierUntil=TickIndex+SkillTiming.Ticks(skill.map_barrier_sec);p.BarrierAt=center;}
        }
        private float TrapBurst(KitZone trap,int target)
        {
            if(!trap.IsTrap||!Trait(trap.Owner)||HeroKey(trap.Owner)!="omela"||
               (trap.AlreadyControlled&(1u<<target))!=0)return 0f;
            foreach(var zone in kitZones)
                if(zone.Owner==trap.Owner&&!zone.IsTrap&&zone.Field.Active(TickIndex)&&zone.Field.Contains(motion.HeroAt(target).Position))
                {FlashTrait(trap.Owner);return trap.Skill.damage*Passives!.omela_trap_fraction*SkillDamagePower(trap.Owner);}
            return 0f;
        }
        private float IskraDirectPower(int i)
        {
            int count=TickIndex<progress[i].ActiveUntil?progress[i].Stacks:0;
            return Trait(i)&&Passives is {} rules&&count+1==rules.iskra_hits?rules.iskra_discharge_multiplier:1f;
        }
        private float OnHeroStrike(int i,int target,float amount,bool basic)
        {
            if(i<0||i>=PlayerCount||hp[i]<=0f||motion.HeroAt(i).Spec.Team==motion.HeroAt(target).Spec.Team)return amount;
            ref var p=ref progress[i];
            if(basic&&Gear(i).crit>0f)
            {
                // A fixed-point accumulator gives one crit per 25 attacks at 4%.
                p.Strikes+= (int)Math.Round(10000f*Math.Clamp(Gear(i).crit,0f,1f));
                if(p.Strikes>=10000){p.Strikes-=10000;amount*=1.5f;}
            }
            if(!Trait(i)||Passives is not {} rules)return amount;
            Vector2 point=motion.HeroAt(i).Position;
            if(TickIndex>=p.ActiveUntil){p.Stacks=0;p.HasStrike=false;}
            switch(HeroKey(i))
            {
                case "veya" when basic:
                    p.ActiveUntil=TickIndex+SkillTiming.Ticks(rules.veya_window_sec);
                    p.Stacks=Math.Min(rules.veya_stack_limit,p.Stacks+1);FlashTrait(i);
                    break;
                case "klin" when hp[target]<=MaxHealth(target)*rules.klin_health_fraction:
                    amount*=rules.klin_damage_multiplier;FlashTrait(i);
                    break;
                case "asteria":
                    p.ActiveUntil=TickIndex+SkillTiming.Ticks(rules.asteria_window_sec);
                    if(++p.Stacks==rules.asteria_hits)
                    {
                        p.Stacks=0;FlashTrait(i);
                        var caster=rosterKits[i];
                        caster.Hasted=TickIndex+SkillTiming.Ticks(rules.asteria_haste_sec);
                        caster.Haste=rules.asteria_speed_multiplier;
                    }
                    break;
                case "mgla":
                    if(HeroVisibility(1-motion.HeroAt(i).Spec.Team,i)==VisibilityState.Invisible && p.Stacks==0)
                    {amount*=rules.mgla_opener_multiplier;p.Stacks=1;p.ActiveUntil=invisibleThrough[i];FlashTrait(i);}
                    break;
                case "iskra":
                    amount*=IskraDirectPower(i);
                    p.ActiveUntil=TickIndex+SkillTiming.Ticks(rules.iskra_window_sec);
                    if(++p.Stacks==rules.iskra_hits){p.Stacks=0;FlashTrait(i);}
                    break;
                case "strizh" when basic:
                    if(p.HasStrike&&Vector2.DistanceSquared(point,p.StrikeAt)>=rules.strizh_reposition_m*rules.strizh_reposition_m)
                    {amount*=rules.strizh_shot_multiplier;FlashTrait(i);}
                    p.StrikeAt=point;p.HasStrike=true;p.ActiveUntil=TickIndex+SkillTiming.Ticks(rules.strizh_window_sec);
                    break;
                case "lada" when basic:
                    p.ActiveUntil=TickIndex+SkillTiming.Ticks(rules.lada_window_sec);
                    p.Stacks=Math.Min(rules.lada_stack_limit,p.Stacks+1);amount*=1f+rules.lada_damage_per_stack*p.Stacks;FlashTrait(i);
                    break;
                case "gorn" when !basic && TickIndex<p.BarrierUntil:
                    if(Vector2.DistanceSquared(p.BarrierAt,motion.HeroAt(target).Position)<=rules.gorn_radius_m*rules.gorn_radius_m)
                    {amount*=rules.gorn_hammer_multiplier;p.BarrierUntil=0;FlashTrait(i);}
                    break;
            }
            return amount;
        }
        private void OnHeroDamage(int i,int target,float lost,bool basic)
        {
            if(i<0||i>=PlayerCount||hp[i]<=0f||lost<=0f||motion.HeroAt(i).Spec.Team==motion.HeroAt(target).Spec.Team)return;
            var gear=Gear(i);
            if(basic&&gear.life_steal>0f)
                hp[i]=Math.Min(MaxHealth(i),hp[i]+lost*Math.Clamp(gear.life_steal,0f,.5f)*HealRate(i));
            if(gear.anti_heal>0f&&gear.anti_heal_sec>0f)
            {
                ref var wound=ref progress[target];
                if(wound.WoundUntil<=TickIndex||gear.anti_heal>=wound.AntiHeal)
                {
                    wound.AntiHeal=Math.Clamp(gear.anti_heal,0f,.6f);
                    wound.WoundUntil=TickIndex+SkillTiming.Ticks(gear.anti_heal_sec);
                }
            }
        }
        private void ProtectAlly(int owner,int target)
        {
            if(owner==target||HeroKey(owner)!="tikhon"||Passives==null)return;
            progress[target].WardOwnerPlusOne=owner+1;
            progress[target].WardTick=TickIndex;
        }
        private void TimelyProtection(int target,float absorbed)
        {
            ref var p=ref progress[target];
            int owner=p.WardOwnerPlusOne-1;
            if(owner<0||!(absorbed>0f))return;
            if(Passives is {} rules&&TickIndex<=p.WardTick+SkillTiming.Ticks(rules.tikhon_rescue_sec))
            {
                FlashTrait(owner);
                if(heroAudit!=null)heroAudit[owner].TimelyShields++;
            }
            p.WardOwnerPlusOne=0;
        }
        // A read-only recommendation. The player can inspect it away from
        // the fountain, but only TryBuyItem authorizes and records a purchase.
        internal int ShopDecision(int hero,out MatchEconomy.PurchaseReason reason)
        {
            reason=MatchEconomy.PurchaseReason.Plan;
            if(Economy==null||Ended||(uint)hero>=(uint)PlayerCount)return 0;
            bool healer=false,mage=false,attacker=false;
            if(Economy.RoleRules.adaptive_shop&&Economy.NewGear)
            {
                int team=motion.HeroAt(hero).Spec.Team;
                for(int j=0;j<PlayerCount;j++)
                {
                    if(motion.HeroAt(j).Spec.Team==team||!CanSeeHero(team,j)||hp[j]<=0f)continue;
                    healer|=HeroKey(j) is "tikhon" or "lada";
                    mage|=economyRoles![j]=="mage";
                    attacker|=economyRoles![j] is "marksman" or "assassin";
                }
            }
            return Economy.BotItem(hero,healer,mage,attacker,out reason);
        }
        internal event Action<int,int,MatchEconomy.PurchaseReason>? Purchased;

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
            Upgrades = upgrades == null ? null : new SkillUpgradeState(upgrades, PlayerCount, seed, Lanes?.HasThreeRoutes == true);
            if(Upgrades!=null&&Lanes?.HasThreeRoutes==true)
                for(int i=0;i<PlayerCount;i++)Upgrades.BindBotKit(i,HeroKey(i));
            economyRoles = new string[PlayerCount];
            effectiveMaxHp = new float[PlayerCount];
            for (int i = 0; i < PlayerCount; i++)
            {
                var hero = motion.HeroAt(i).Spec;
                economyRoles[i] = rolesByHeroId.TryGetValue(hero.Id, out var role) ? role : "";
                Economy.Open(i, economyRoles[i], hero.Team, HeroKey(i));
                effectiveMaxHp[i] = hero.MaxHealth;
            }
        }

        public float MaxHealth(int index) => effectiveMaxHp?[index] ?? motion.HeroAt(index).Spec.MaxHealth;
        public float LevelPower(int index) => Economy?.DamageFactor(index) ?? 1f;
        public float MoveSpeedBonus(int index) => Economy?.Bonus(index).MoveSpeed ?? 0f;
        public float AttackDamageBonus(int index) => (Economy?.Bonus(index).AttackDamage??0f)+(Neutrals?.TurtleAdaptiveAttack(this,index)??0f);
        internal float SkillDamagePower(int index)=>LevelPower(index)*(1f+Math.Min(.5f,
            ((Neutrals?.TurtleAdaptiveAttack(this,index)??0f)+(Economy?.JungleAdaptiveAttack(index)??0f)+(Magical(index)?Gear(index).magic_power:0f))/Math.Max(1f,attacks[index].Damage)));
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
            return Economy?.ShopAvailable(index, hp[index] > 0f, PracticeShop(index)?EconomyCore(h.Spec.Team):h.Position, EconomyCore(h.Spec.Team),
                economyFountainRadius, Ended) == true;
        }

        public bool TryBuyItem(int index, int item, MatchEconomy.PurchaseReason reason=MatchEconomy.PurchaseReason.Manual)
        {
            var h = motion.HeroAt(index);
            if (Economy?.TryBuy(index, item, hp[index] > 0f, PracticeShop(index)?EconomyCore(h.Spec.Team):h.Position, EconomyCore(h.Spec.Team),
                economyFountainRadius, Ended) != true) return false;
            SyncEconomyHealth(index);
            RecordLocalReplayAction(ReplayActionKind.Buy,index,item);
            Purchased?.Invoke(index,item,reason);
            return true;
        }

        private void SyncEconomyHealth(int index)
        {
            if (Economy == null || effectiveMaxHp == null) return;
            float prior = effectiveMaxHp[index], next = Economy.MaxHealth(index, motion.HeroAt(index).Spec.MaxHealth);
            effectiveMaxHp[index] = next;
            // Preserve full health exactly even when fractional growth changes
            // the exponent. Rounding a full hero down can trigger a needless heal.
            if (hp[index] > 0f && next != prior)
                hp[index] = hp[index] >= prior ? next : Math.Min(next, hp[index] + (next - prior));
        }

        private void BeginEconomyTick(uint tick)
        {
            Economy?.AdvanceIncome(tick);
            if (Economy?.Enabled != true) return;
            for (int i = 0; i < PlayerCount; i++)
            {
                if (IsControlled(i) || !CanShop(i)) continue;
                int item = ShopDecision(i,out var reason);
                if (item != 0) TryBuyItem(i, item,reason);
            }
        }

        private void CreditRoamEscort(uint tick)
        {
            if (Economy == null || !Economy.MapRolesEnabled || Economy.RoleRules.roam_escort_xp_per_sec <= 0 ||
                tick > Economy.RoleRules.roam_escort_until_sec * MatchMotion.TickRate) return;
            float radiusSq = Economy.XpShareRadius * Economy.XpShareRadius;
            for (int i = 0; i < PlayerCount; i++)
            {
                if (PositionRole(i) != ArenaRole.Roam || hp[i] <= 0 || Economy.Level(i) != 1 ||
                    recall?.Active(i) == true || AtFountain(i)) continue;
                var escort = motion.HeroAt(i);
                double leader = 0;
                for (int j = 0; j < PlayerCount; j++)
                {
                    if (hp[j] <= 0 || PositionRole(j) is ArenaRole.Roam or ArenaRole.Jungle ||
                        motion.HeroAt(j).Spec.Team != escort.Spec.Team || recall?.Active(j) == true || AtFountain(j) ||
                        Vector2.DistanceSquared(escort.Position, motion.HeroAt(j).Position) > radiusSq) continue;
                    leader = Math.Max(leader, Economy.Xp(j));
                }
                Economy.GrantEscortXp(i, leader, tick);
            }
        }

        private void EndEconomyTick(uint tick)
        {
            if (Economy == null) return;
            Economy.AdvanceTrickle(tick);
            if (tick % MatchMotion.TickRate == 0) CreditRoamEscort(tick);
            for (int i = 0; i < PlayerCount; i++)
            {
                SyncEconomyHealth(i);
                Upgrades?.Advance(i, Economy.Level(i), tick, economyRoles![i], !IsControlled(i));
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
