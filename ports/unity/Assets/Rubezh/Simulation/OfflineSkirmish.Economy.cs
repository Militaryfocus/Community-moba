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
        private float HealRate(int i) => PlanHealing(i) *
            (TickIndex < progress[i].WoundUntil ? 1f - progress[i].AntiHeal : 1f);
        internal float StructurePower(int i,bool outer)
        {
            if(!outer||i<0||Economy==null||HeroKey(i)!="strizh")return 1f;
            float fraction=Economy.RoleRules.strizh_outer_fraction;
            return fraction>0f&&fraction<=1f?fraction:1f;
        }
        internal string BuildHero(int i)=>HeroKey(i);
        internal float PreviewSpeed(int seat,MatchEconomy projected)
        {
            if(Economy==null||!projected.Frozen)throw new InvalidOperationException("Expected a fixed item projection");
            float delta=projected.Bonus(0).MoveSpeed-Economy.Bonus(seat).MoveSpeed;
            return motion.HeroAt(seat).Spec.MoveSpeed*MovementSpeedFactor(seat,TickIndex,delta);
        }
        internal (float Hp,float Attack,float Rate,float Cooldown) PreviewLoadout(int seat,MatchEconomy projected)
        {
            if(Economy==null || !projected.Frozen)throw new InvalidOperationException("Expected a fixed item projection");
            var owned=Economy.Bonus(seat);
            var planned=projected.Bonus(0);
            float cooldown=(UpgradeSkill(seat,0)?.cooldown??0f)*projected.CooldownFactor(0)*
                (Upgrades?.Cooldown(seat,0)??1f)*(Neutrals?.PurpleCooldownFactor(seat,TickIndex)??1f);
            return (MaxHealth(seat)-owned.Hp+planned.Hp,BasicPreview(seat,planned.AttackDamage-owned.AttackDamage),
                AttacksPerSecond(AttackInterval(seat,projected.Traits(0).attack_speed)),cooldown);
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
            return (stacks,left,TickIndex<p.BarrierNotice?p.BarrierResult:0,TeamGuardActive(i,LocalTeam),p.Prevented,TickIndex<p.ProcUntil,Trait(i));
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
        private float OnHeroStrike(int i,int target,float amount,bool basic,out bool critical)
        {
            critical=false;
            if(i<0||i>=PlayerCount||hp[i]<=0f||motion.HeroAt(i).Spec.Team==motion.HeroAt(target).Spec.Team)return amount;
            ref var p=ref progress[i];
            if(basic&&Gear(i).crit>0f)
            {
                // A fixed-point accumulator gives one crit per 25 attacks at 4%.
                p.Strikes+= (int)Math.Round(10000f*Math.Clamp(Gear(i).crit,0f,1f));
                if(p.Strikes>=10000){p.Strikes-=10000;amount*=1.5f;critical=true;}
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
            if(basic)RecoverEnergy(i);
            if(basic&&gear.life_steal>0f)
                RestoreFromDamage(i,lost*Math.Clamp(gear.life_steal,0f,.5f));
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
        // Preparation chooses a recommendation policy. Real purchases still
        // travel through the same authoritative player or bot command.
        public void SetShopStyle(int seat, int style)
        {
            if (Economy == null || TickIndex != 0 || Ended)
                throw new InvalidOperationException("Set shop style after configuring the economy and before kickoff.");
            Economy.SetShopStyle(seat, style);
        }

        private bool CanRestoreHealth(int seat)
        {
            if (Gear(seat).life_steal > 0f) return true;
            if (seat >= rosterKits.Length || rosterKits[seat].Spec?.skills is not { } skills) return false;
            foreach (var skill in skills) if (skill.kind == "heal") return true;
            return false;
        }

        // A read-only recommendation. The player can inspect it away from
        // the fountain, but only TryBuyItem authorizes and records a purchase.
        internal int ShopDecision(int hero,out MatchEconomy.PurchaseReason reason)
        {
            reason=MatchEconomy.PurchaseReason.Plan;
            if(Economy==null||Ended||(uint)hero>=(uint)PlayerCount)return 0;
            int healing = 0, magic = 0, attacks = 0;
            if(Economy.RoleRules.adaptive_shop&&Economy.NewGear)
            {
                int team=motion.HeroAt(hero).Spec.Team;
                for(int j=0;j<PlayerCount;j++)
                {
                    if(motion.HeroAt(j).Spec.Team==team||!CanSeeHero(team,j)||hp[j]<=0f)continue;
                    // Inspect only confirmed contacts. Each visible opponent
                    // contributes their level to the applicable threat types.
                    int weight = Economy.Level(j);
                    if (CanRestoreHealth(j)) healing += weight;
                    if (economyRoles![j] == "mage") magic += weight;
                    if (economyRoles[j] is "marksman" or "assassin" or "fighter") attacks += weight;
                }
            }
            return Economy.BotItem(hero, healing, magic, attacks, out reason);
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
        public float MoveSpeedBonus(int index) => (Economy?.Bonus(index).MoveSpeed ?? 0f) + PlanSpeed(index);
        public float AttackDamageBonus(int index) => (Economy?.Bonus(index).AttackDamage ?? 0f) +
            (Neutrals?.TurtleAdaptiveAttack(this, index) ?? 0f) + PlanAttack(index);
        internal float SkillDamagePower(int index)=>LevelPower(index)*(1f+Math.Min(.5f,
            ((Neutrals?.TurtleAdaptiveAttack(this,index)??0f)+(Economy?.JungleAdaptiveAttack(index)??0f)+JungleShift(index,1)+(Magical(index)?Gear(index).magic_power:0f))/Math.Max(1f,attacks[index].Damage)));
        public float ItemCooldownFactor(int index) => Economy?.CooldownFactor(index) ?? 1f;
        public float SkillCooldownFactor(int index, int slot) => ItemCooldownFactor(index) * (Upgrades?.Cooldown(index, slot) ?? 1f) * (Neutrals?.PurpleCooldownFactor(index,TickIndex)??1f);
        public float SkillPowerFactor(int index, int slot, string skillNameKey) => (Upgrades?.Power(index, slot, skillNameKey) ?? 1f)*ChargePower(index);

        // User input uses 1-based skill buttons. The upgrade paths and kit
        // arrays use zero-based slots. All cast paths share this level gate.
        public int SkillUnlockLevel(int button) => button >= 1 && button <= 3
            ? Upgrades?.UnlockLevel(button - 1) ?? 1 : int.MaxValue;
        public bool SkillUnlocked(int hero, int button) => (uint)hero < (uint)PlayerCount &&
            (Economy?.Level(hero) ?? 1) >= SkillUnlockLevel(button);

        public bool ChooseUpgrade(int index, int level, SkillUpgradeState.Choice choice)
        {
            bool accepted=!Ended&&Upgrades?.Choose(index,level,choice,TickIndex)==true;
            if(accepted)RecordLocalReplayAction(ReplayActionKind.Upgrade,index,level,(int)choice);
            return accepted;
        }

        private Vector2 EconomyCore(int team) => (team == 0 ? -1f : 1f) * economyRedCore;

        public bool CanShop(int index)
        {
            if (Training?.Lesson!=null || (uint)index >= (uint)PlayerCount || !CourseShopOpen(index)) return false;
            var h = motion.HeroAt(index);
            return Economy?.ShopAvailable(index, hp[index] > 0f, (PracticeShop(index)||Expedition!=null)?EconomyCore(h.Spec.Team):h.Position, EconomyCore(h.Spec.Team),
                economyFountainRadius, Ended) == true;
        }

        public bool TryBuyItem(int index, int item, MatchEconomy.PurchaseReason reason=MatchEconomy.PurchaseReason.Manual)
        {
            if (Training?.Lesson!=null || (uint)index >= (uint)PlayerCount || !CourseShopOpen(index)) return false;
            var h = motion.HeroAt(index);
            if (Economy?.TryBuy(index, item, hp[index] > 0f, (PracticeShop(index)||Expedition!=null)?EconomyCore(h.Spec.Team):h.Position, EconomyCore(h.Spec.Team),
                economyFountainRadius, Ended) != true) return false;
            SyncEconomyHealth(index);
            RecordLocalReplayAction(ReplayActionKind.Buy,index,item);
            Purchased?.Invoke(index,item,reason);
            return true;
        }

        // Post-match percentages use the sealed scoreboard. Subtract the
        // opening grant from both numerator and denominator, never purchases.
        // An empty team total is undefined, distinct from zero contribution.
        internal (double? Participation, double? DamageShare, double? GoldPerMinute, double? GoldShare)
            ResultShares(int seat)
        {
            if (FinalResult is not { } result) return default;
            var row = result.Players[seat];
            int start = Math.Max(0, Economy?.RoleRules.starting_gold ?? 0);
            long kills = 0, damage = 0, income = 0;
            for (int i = 0; i < result.Players.Count; i++)
            {
                var ally = result.Players[i];
                if (ally.Team != row.Team) continue;
                kills += ally.Kills;
                damage += ally.Damage;
                income += Math.Max(0, ally.Gold - start);
            }
            int earned = Math.Max(0, row.Gold - start);
            static double? Share(long value, long total) => total > 0 ? 100d * value / total : (double?)null;
            return (Share(row.Kills + row.Assists, kills), Share(row.Damage, damage),
                result.Tick > 0 ? 60d * MatchMotion.TickRate * earned / result.Tick : (double?)null,
                Share(earned, income));
        }

        private void SyncEconomyHealth(int index)
        {
            if (Economy == null || effectiveMaxHp == null) return;
            float prior = effectiveMaxHp[index], next = Economy.MaxHealth(index, motion.HeroAt(index).Spec.MaxHealth);
            if(Expedition is {} match && match.Rival==index && match.RivalHp>0)next=match.RivalHp;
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
                if (IsControlled(i) || !Economy.CanAffordGear(i) || !CanShop(i)) continue;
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
            if(waveOffer!=null||forgeMoves!=null)AdvanceLabDeals();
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
            if (Economy == null || (uint)victim >= (uint)PlayerCount) return;
            if (killer < 0) { Economy.MarkDeath(victim); return; }
            if (killer >= PlayerCount) return;
            Economy.GrantHeroKill(killer, victim, assists);
            SyncEconomyHealth(killer);
            if (assists != null)
                for (int i = 0; i < assists.Count; i++)
                    if ((uint)assists[i] < (uint)PlayerCount) SyncEconomyHealth(assists[i]);
        }

        // The two optional rules are intentionally restricted to unrecorded
        // practice. Saved matches and network inputs cannot opt into either one.
        private MatchEconomy.EconomyExperiments? LabRules=>
            Training is {Lesson:null,Racer:null,Scout:null}&&!Ended&&!IsRecordingReplay?
            Economy?.RoleRules.experiments:null;
        private sealed class ForgeMove
        {
            internal int Previous,Next,Count;
            internal bool Spent;
            internal uint Ends,LastHit;
        }
        private ForgeMove?[]? forgeMoves;
        internal uint MovingUntil(int i)=>forgeMoves?[i]?.Ends??0;
        internal bool CanMoveForge(int i,int next)
        {
            if(LabRules is not {move_reforge:true,forge_ticks:>0,forge_after_seconds:>0} r||
                (uint)i>=(uint)PlayerCount||TickIndex<r.forge_after_seconds*MatchMotion.TickRate||hp[i]<=0||
                forgeMoves?[i]!=null||Economy==null||Economy.ReforgedItem(i)==0||Economy.ReforgedItem(i)==next||
                !Economy.Owns(i,next))return false;
            var h=motion.HeroAt(i);
            return Vector2.DistanceSquared(h.Position,EconomyCore(h.Spec.Team))<=economyFountainRadius*economyFountainRadius;
        }
        internal bool StartForgeMove(int i,int next)
        {
            if(!CanMoveForge(i,next))return false;
            forgeMoves??=new ForgeMove?[PlayerCount];
            forgeMoves[i]=new ForgeMove{Previous=Economy!.ReforgedItem(i),Next=next,Count=Economy.OwnedCount(i),
                Ends=TickIndex+(uint)LabRules!.forge_ticks,LastHit=combatHitTick[i]};
            return true;
        }
        internal void CancelForgeMove(int i)
        {
            if((uint)i<(uint)PlayerCount&&forgeMoves?[i] is {Spent:false})forgeMoves[i]=null;
        }
        private sealed class WaveOffer
        {
            internal int Senior,Junior,Route,Enemy;
            internal uint Birth;
            internal bool Agreed;
        }
        private WaveOffer? waveOffer;
        internal int WaveDealPhase=>waveOffer==null?0:waveOffer.Agreed?2:1;
        internal int WavePartner=>waveOffer?.Junior??-1;
        internal bool GiftPractice=>Training?.Mode==Exercise.Wave&&LabRules is {wave_gift:true,gift_level_gap:>0};
        private bool IsLaner(int i)=>PositionRole(i) is ArenaRole.Exp or ArenaRole.Mid or ArenaRole.Gold;
        private static bool InWave(LaneCombat.Creep c,WaveOffer g)=>c.Team==g.Enemy&&c.Route==g.Route&&
            c.ReviewWave==g.Birth&&!c.IsSummon&&!c.IsLord&&
            c.Kind is not (LaneCombat.CreepKind.Escort or LaneCombat.CreepKind.Companion);
        private bool WaveAlive(WaveOffer g)
        {
            if(!GiftPractice||hp[g.Senior]<=0||hp[g.Junior]<=0)return false;
            foreach(var c in Lanes!.Creeps)if(c.Health>0&&InWave(c,g))return true;
            return false;
        }
        internal bool OfferWave(int senior,int junior,int route,uint birth)
        {
            if(waveOffer!=null||!GiftPractice||birth==0||!IsLaner(senior)||!IsLaner(junior)||
               senior==junior||hp[senior]<=0||hp[junior]<=0)return false;
            int team=motion.HeroAt(senior).Spec.Team;
            if(team!=motion.HeroAt(junior).Spec.Team||Economy!.Level(senior)-Economy.Level(junior)<LabRules!.gift_level_gap)return false;
            var offer=new WaveOffer{Senior=senior,Junior=junior,Route=route,Enemy=1-team,Birth=birth};
            foreach(var c in Lanes!.Creeps)
            {
                if(c.Health<=0||!InWave(c,offer)||!CanSeePoint(team,c.Position,c.BodyRadius))continue;
                waveOffer=offer;return true;
            }
            return false;
        }
        internal bool AcceptWave(int junior)
        {
            if(waveOffer is not {Agreed:false} g||g.Junior!=junior||!WaveAlive(g)||
               Economy!.Level(g.Senior)-Economy.Level(junior)<LabRules!.gift_level_gap)return false;
            g.Agreed=true;return true;
        }
        internal void CancelWaveDeal(int seat)
        {
            if(waveOffer is {} g&&(seat==g.Senior||seat==g.Junior))waveOffer=null;
        }
        // The wave exercise places only the middle wave in front of the player.
        internal bool ProposePracticeWave()
        {
            if(!GiftPractice)return false;
            foreach(var c in Lanes!.Creeps)
            {
                if(c.Health<=0||c.Team==LocalTeam||c.Route!=1||c.ReviewWave==0||
                    !CanSeePoint(LocalTeam,c.Position,c.BodyRadius))continue;
                for(int seat=0;seat<PlayerCount;seat++)
                    if(OfferWave(humanIndex,seat,c.Route,c.ReviewWave))return true;
            }
            return false;
        }
        private void AdvanceLabDeals()
        {
            if(waveOffer is {} g&&!WaveAlive(g))waveOffer=null;
            if(forgeMoves==null)return;
            for(int i=0;i<PlayerCount;i++)
            {
                if(forgeMoves[i] is not {Spent:false} move)continue;
                var h=motion.HeroAt(i);
                if(LabRules?.move_reforge!=true||hp[i]<=0||move.LastHit!=combatHitTick[i]||
                    Economy!.OwnedCount(i)!=move.Count||Economy.ReforgedItem(i)!=move.Previous||
                    Vector2.DistanceSquared(h.Position,EconomyCore(h.Spec.Team))>economyFountainRadius*economyFountainRadius)
                {forgeMoves[i]=null;continue;}
                if(TickIndex<move.Ends)continue;
                if(Economy.ExchangeRanks(i,move.Previous,move.Next)){move.Spent=true;move.Ends=0;}
                else forgeMoves[i]=null;
            }
        }

        private bool IndependentLaneIncome(int i)=>Economy?.MapRolesEnabled==true&&
            (PositionRole(i)==ArenaRole.Roam||PositionRole(i)==ArenaRole.Jungle&&
             TickIndex<Economy.RoleRules.jungle_lane_window_sec*MatchMotion.TickRate);

        private float SeparateFraction(int seat,int others,int ordinary)
        {
            var r=Economy!.RoleRules;
            return PositionRole(seat)==ArenaRole.Roam?
                (others>0?r.roam_shared_fraction:TickIndex<r.roam_solo_window_sec*MatchMotion.TickRate?r.roam_solo_fraction:1f):
                (ordinary>0?0f:r.jungle_solo_lane_fraction);
        }

        // Assumes the player stays in range of the currently visible wave.
        // Never consult a bot's target, path or planned movement for this estimate.
        internal (int Count,double Solo,double Shared) VisibleLaneXp(int seat,int route)
        {
            if(Economy==null||Lanes==null||hp[seat]<=0f||double.IsInfinity(Economy.RemainingXp(seat)))return default;
            int team=motion.HeroAt(seat).Spec.Team;
            float radius=Economy.XpShareRadius;
            int count=0;
            double solo=0d,shared=0d;
            foreach(var c in Lanes.Creeps)
            {
                if(c.Health<=0||c.Team==team||c.Route!=route||c.IsSummon||c.IsLord||
                    c.Kind is LaneCombat.CreepKind.Escort or LaneCombat.CreepKind.Companion||
                    !CanSeePoint(team,c.Position,c.BodyRadius))continue;
                int ordinary=0,others=0;
                for(int i=0;i<PlayerCount;i++)
                {
                    if(i==seat||hp[i]<=0f||motion.HeroAt(i).Spec.Team!=team||
                       Vector2.DistanceSquared(motion.HeroAt(i).Position,c.Position)>radius*radius)continue;
                    others++;
                    if(!IndependentLaneIncome(i))ordinary++;
                }
                count++;
                if(IndependentLaneIncome(seat))
                {
                    solo+=Economy.CreepShare(1,c.XpMultiplier*SeparateFraction(seat,0,0));
                    shared+=Economy.CreepShare(1,c.XpMultiplier*SeparateFraction(seat,others,ordinary));
                }
                else
                {
                    solo+=Economy.CreepShare(1,c.XpMultiplier);
                    shared+=Economy.CreepShare(1+ordinary,c.XpMultiplier);
                }
            }
            return(count,solo,shared);
        }

        // Proximity and last hits draw from one reward. A long-range finisher
        // earns only the unshared portion when allies have already taken a share.
        internal void CreditEconomyCreep(int team, Vector2 position, int finisher = -1, float xpMultiplier = 1f,
            float goldMultiplier = 1f, float nearbyGoldFraction = 0f, float shareBonus = 0f,
            LaneCombat.Creep? source=null)
        {
            if(Watch!=null)ObserveWatchWave(team,position);
            if (Economy == null) return;
            float radiusSq = Economy.XpShareRadius * Economy.XpShareRadius;
            int nearest = -1;
            float closest = float.PositiveInfinity;
            creepXpRecipients.Clear();
            independentRecipients.Clear();
            if ((uint)finisher >= (uint)PlayerCount || motion.HeroAt(finisher).Spec.Team == team)
                finisher = -1;
            bool separateHit = finisher >= 0 && IndependentLaneIncome(finisher);
            bool finisherInRange = false;
            for (int i = 0; i < PlayerCount; i++)
            {
                var h = motion.HeroAt(i);
                if (hp[i] <= 0f || h.Spec.Team == team) continue;
                float distance = Vector2.DistanceSquared(h.Position, position);
                if (distance > radiusSq) continue;
                if (i == finisher) finisherInRange = true;
                if (IndependentLaneIncome(i)) independentRecipients.Add(i);
                else
                {
                    creepXpRecipients.Add(i);
                    if (distance < closest) { closest = distance; nearest = i; }
                }
            }

            // Roam and the opening jungler never shrink the lane pool. Even
            // a ranged assist from outside the radius routes a stolen last hit
            // to the nearest eligible ally. Only nearby heroes receive XP.
            int count = creepXpRecipients.Count;
            int present = count + independentRecipients.Count;
            if (separateHit && !finisherInRange) independentRecipients.Add(finisher);
            foreach (int i in independentRecipients)
            {
                bool near = i != finisher || finisherInRange;
                float fraction = SeparateFraction(i,present-(near?1:0),count);
                if (near)
                {
                    Economy.GrantSoloCreepXp(i, xpMultiplier * fraction);
                    SyncEconomyHealth(i);
                }
                Economy.GrantGold(i, MatchEconomy.GoldReward.Creep, goldMultiplier * fraction);
            }
            if(source!=null&&waveOffer is {Agreed:true} gift&&GiftPractice&&finisher==gift.Senior&&
                InWave(source,gift)&&creepXpRecipients.Contains(gift.Senior)&&creepXpRecipients.Contains(gift.Junior))
                finisher=gift.Junior;
            if (separateHit) finisher = nearest;
            Economy.GrantCreepXp(creepXpRecipients, xpMultiplier);
            float nearby = count > 0 ? Math.Clamp(nearbyGoldFraction, 0f, 1f) : 0f;
            float share = nearby > 0f ? nearby * (1f + shareBonus * (count - 1)) / count : 0f;
            foreach (int i in creepXpRecipients)
            {
                SyncEconomyHealth(i);
                if (share > 0f) Economy.GrantGold(i, MatchEconomy.GoldReward.Creep, goldMultiplier * share);
            }
            if (finisher >= 0)
                Economy.GrantGold(finisher, MatchEconomy.GoldReward.Creep, goldMultiplier * (1f - nearby));
        }

        internal void CreditEconomyCamp(int killer, Vector2 position = default)
        {
            if (Economy == null || (uint)killer >= (uint)PlayerCount) return;
            ObserveMeritCamp(killer);
            int owner = killer;
            float reward = 1f;
            if (Economy.MapRolesEnabled)
            {
                var r = Economy.RoleRules;
                int team = motion.HeroAt(killer).Spec.Team;
                int roam = -1, nearest = -1, jungler = -1;
                float radiusSq = Economy.XpShareRadius * Economy.XpShareRadius, closest = float.PositiveInfinity;
                for (int i = 0; i < PlayerCount; i++)
                {
                    var h = motion.HeroAt(i);
                    if (hp[i] <= 0f || h.Spec.Team != team) continue;
                    float distance = Vector2.DistanceSquared(h.Position, position);
                    if (distance > radiusSq) continue;
                    if (PositionRole(i) == ArenaRole.Roam) { roam = i; continue; }
                    if (PositionRole(i) == ArenaRole.Jungle) jungler = i;
                    if (distance < closest) { nearest = i; closest = distance; }
                }
                if (PositionRole(killer) == ArenaRole.Roam)
                {
                    roam = killer;
                    if (nearest >= 0) owner = jungler >= 0 ? jungler : nearest;
                }
                if (roam >= 0)
                {
                    float f = owner != roam ? r.roam_shared_fraction :
                        TickIndex < r.roam_solo_window_sec * MatchMotion.TickRate ? r.roam_solo_fraction : 1f;
                    Economy.GrantGold(roam, MatchEconomy.GoldReward.Camp, f);
                    Economy.GrantCampXp(roam, f);
                    SyncEconomyHealth(roam);
                    if (owner == roam) return;
                }
                if (PositionRole(owner) != ArenaRole.Jungle &&
                    TickIndex < r.jungle_lane_window_sec * MatchMotion.TickRate)
                    reward = Math.Clamp(r.laner_opening_camp_fraction, 0f, 1f);
            }
            Economy.GrantGold(owner, MatchEconomy.GoldReward.Camp, reward);
            Economy.GrantCampXp(owner, reward);
            Economy.CreditJungleStack(owner);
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
                if(gold==MatchEconomy.GoldReward.Tower && FieldVariant==3)
                    Economy.GrantMapGold(i,FieldBalance.tower_bonus);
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
