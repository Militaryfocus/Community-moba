#nullable enable
using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // One bounded, locale-independent value for the picker, replay and simulation.
    // The ban is already reflected in the roster. A jungle position owns its spell.
    public readonly struct BattlePlan
    {
        public readonly int Code;
        private BattlePlan(int code) => Code=code;
        public const int Fields=11;
        public static int Choices(int field) => field switch
        {
            0=>6,1=>12,2=>7,3 or 4 or 5 or 6 or 7=>3,8=>4,9=>5,10=>3,
            _=>throw new ArgumentOutOfRangeException(nameof(field))
        };
        private static int Place(int field)
        {
            int m=1;
            for(int i=0;i<field;i++)m*=Choices(i);
            return m;
        }
        public int Value(int field)=>Code/Place(field)%Choices(field);
        public BattlePlan With(int field,int choice)
        {
            if(choice<0||choice>=Choices(field))throw new ArgumentOutOfRangeException(nameof(choice));
            return new BattlePlan(Code+(choice-Value(field))*Place(field));
        }
        public static bool Decode(int code,out BattlePlan plan)
        {
            bool valid=code>=0&&code<Place(Fields);
            plan=valid?new BattlePlan(code):default;
            return valid;
        }
        public int Field=>Value(9);
        public int Position=>Value(0);
        public int Emblem=>Value(2);
        public TargetPriority Priority=>(TargetPriority)Value(6);
        public int Shop=>Value(7);
        public int Roaming=>Value(8);
        public int SpellFor(ArenaRole role)
        {
            if(role==ArenaRole.Jungle)return 0;
            if(Value(1)!=0)return Value(1);
            return role switch { ArenaRole.Exp=>7,ArenaRole.Gold=>2,ArenaRole.Mid=>11,_=>4 };
        }

        // Both sides submit before seeing the other decision. A combined vacancy
        // rolls both removals back. Mirrored picks are legal in this series.
        internal static (int[] Pool,bool Conflict) ResolveBans(IReadOnlyList<string> classes,
            IReadOnlyList<int> candidates,int left,int right)
        {
            var kept=new List<int>(candidates);
            var baseline=kept.ToArray();
            ArenaRoles.Draft(classes,baseline);
            if(ArenaRoles.CanBan(classes,baseline,-1,left))kept.Remove(left);
            if(ArenaRoles.CanBan(classes,baseline,-1,right))kept.Remove(right);
            try{ArenaRoles.Draft(classes,kept);}
            catch(ArgumentException){return (baseline,true);}
            return(kept.ToArray(),false);
        }

        // The lobby and the match use the same arithmetic, including the order of
        // operations. Pass a field to preview that one talent without its neighbours.
        internal (float Attack,float Speed,float Defense,float Recovery,float Rate)
            Bonuses(LoadoutRules cfg,int onlyField=-1)
        {
            int e=onlyField<0||onlyField==2?Emblem:-1;
            int first=onlyField<0||onlyField==3?Value(3):-1;
            int second=onlyField<0||onlyField==4?Value(4):-1;
            int third=onlyField<0||onlyField==5?Value(5):-1;
            float attack=cfg.power*((e==1||e==3?1f:0f)+(first==1?1f:0f));
            float speed=cfg.pace*((e==4||e==6?1f:0f)+(second==1?1f:0f));
            float defense=cfg.ward*((e==2||e==5?1f:0f)+(first==2?1f:0f)+(third==2?1f:0f));
            float recovery=cfg.recovery*((e==0||e==6?.5f:0f)+(third==1?1f:0f)+(second==2?.5f:0f));
            float rate=cfg.tempo*((e==1||e==4?.5f:0f)+(first==0?.5f:0f));
            if(second==0)attack+=cfg.power*.5f;
            if(third==0)speed+=cfg.pace*.5f;
            if(e==3)speed+=cfg.pace*.5f;
            if(e==5)recovery+=cfg.recovery*.5f;
            return (attack,speed,defense,recovery,rate);
        }
    }

    [Serializable] public sealed class LoadoutRules
    {
        public float mana,energy,mana_recovery,energy_recovery,energy_on_hit,refund_interval,purple_cost,
            fountain_recovery,charge_power;
        public int max_charges;
        public float[] mana_cost=Array.Empty<float>(),energy_cost=Array.Empty<float>();
        public float[] cooldown=Array.Empty<float>(),duration=Array.Empty<float>();
        public float power,pace,ward,recovery,tempo,radius,shot_range,push,dash,shot_damage,fury,sprint,
            pulse,aegis,retort,guard,finish,missing,regeneration,regen_cooldown,regen_duration,
            roam_radius,roam_unlock,favor,favor_cd,veil_sec,veil_cd,hunt_travel,hunt_bonus;
        internal void Validate()
        {
            static void Check(float v,float cap)
            {
                if(!(v>0f&&v<=cap))throw new ArgumentException("Invalid loadout balance.");
            }
            if(cooldown==null||duration==null||cooldown.Length!=12||duration.Length!=12)
                throw new ArgumentException("Expected 12 spell entries.");
            for(int i=1;i<12;i++)
            {
                Check(cooldown[i],600);
                if(i!=1&&i!=9&&i!=11)Check(duration[i],30);
                else if(duration[i]!=0f)throw new ArgumentException("Unexpected spell duration.");
            }
            foreach(float v in new[]{power,pace,radius,shot_range,push,dash,shot_damage,finish,regen_cooldown,regen_duration,
                roam_radius,roam_unlock,favor_cd,veil_sec,veil_cd,hunt_travel})Check(v,600);
            foreach(float v in new[]{ward,recovery,tempo,fury,sprint,pulse,aegis,retort,guard,missing,regeneration,favor,hunt_bonus})Check(v,.75f);
            Check(ward,.1f);
            Check(mana,10000);Check(energy,10000);Check(max_charges,10);
            Check(energy_on_hit,energy);Check(refund_interval,60);Check(charge_power,1);
            Check(mana_recovery,mana);Check(energy_recovery,energy);Check(fountain_recovery,1);Check(purple_cost,1);
            if(mana_cost==null||energy_cost==null||mana_cost.Length!=3||energy_cost.Length!=3)
                throw new ArgumentException("Expected one resource cost per button.");
            foreach(float cost in mana_cost)Check(cost,mana);
            foreach(float cost in energy_cost)Check(cost,energy);
        }
    }

    public sealed partial class OfflineSkirmish
    {
        // Two basic cycles against a standing target. Three immediate skill
        // payments assume no hits, no regeneration, no purple buff and no items.
        internal static (float Seconds,float Left,int Blocked,float Hit,SkillPool Pool) Forecast(
            BattlePlan plan,MatchEconomy.Config config,SkillUpgradeState skills,string hero,string role,
            int level,float cooldown,float hp)
        {
            var cfg=config.Economy.loadout??throw new InvalidOperationException("Missing loadout balance");
            var wallet=new MatchEconomy(config,1);
            wallet.Open(0,role,0,hero);
            wallet.GrantXp(0,wallet.XpForLevel(level));
            if(wallet.Level(0)!=level)throw new ArgumentOutOfRangeException(nameof(level));
            var stats=plan.Bonuses(cfg);
            var pool=PoolFor(hero);
            float left=pool==SkillPool.Charge?0:PoolLimit(cfg,pool);
            int blocked=0;
            for(int i=0;i<3;i++)
            {
                float cost=BaseCost(cfg,pool,i);
                if(level<skills.UnlockLevel(i)||cost>left){blocked=i+1;break;}
                if(pool==SkillPool.Charge)left=left>=cfg.max_charges?0:left+1;
                else left-=cost;
            }
            float hit=wallet.CombatTraits(0).Taken(100f,wallet.MaxHealth(0,hp),false,default)*PlanArmor(stats.Defense);
            return(2f/AttacksPerSecond(AttackCycle(cooldown,stats.Rate)),left,blocked,hit,pool);
        }
        private static float PlanArmor(float defense)=>1f-defense;

        private struct PlanState
        {
            internal BattlePlan Plan;
            internal int Spell,Destination,Blessing;
            internal uint Ready,Until,NextPulse,RegenAt,RegenUntil,VeilUntil,RoamAt;
            internal float Attack,Speed,Defense,Recovery,Rate,Travel;
            internal Vector2 Last;
        }
        private PlanState[] plans=Array.Empty<PlanState>();
        private LoadoutRules rules=null!;
        private void ConfigurePlans(ArenaRole[] roles,BattlePlan selected)
        {
            if(Economy?.RoleRules.loadout is not {} cfg)
            {
                if(selected.Code!=0)throw new InvalidOperationException("Missing loadout balance.");
                return;
            }
            cfg.Validate();
            rules=cfg;
            SetupField(selected.Field);
            PrepareReserves();
            plans=new PlanState[roles.Length];
            for(int i=0;i<roles.Length;i++)
            {
                ref var p=ref plans[i];
                var plan=i==humanIndex?selected:default;
                p.Plan=plan;
                p.Spell=plan.SpellFor(roles[i]);
                p.Blessing=roles[i]==ArenaRole.Roam?plan.Roaming:-1;
                p.Last=motion.HeroAt(i).Position;
                var bonus=plan.Bonuses(cfg);
                p.Attack=bonus.Attack;
                p.Speed=bonus.Speed;
                p.Defense=bonus.Defense;
                p.Recovery=bonus.Recovery;
                p.Rate=bonus.Rate;
                SetTargetPriority(i,plan.Priority);
                SetShopStyle(i,plan.Shop);
            }
        }
        private bool Planned(int i)=>(uint)i<(uint)plans.Length;
        private int JunglePath(int seat)=>Planned(seat)?plans[seat].Plan.Value(10):0;
        private float PlanAttack(int i)=>(Planned(i)?plans[i].Attack:0f)+JungleShift(i,1);
        private float PlanSpeed(int i)=>(Planned(i)?plans[i].Speed:0f)+JungleShift(i,0);
        private float PlanHealing(int i)=>Planned(i)?1f+plans[i].Recovery:1f;
        private bool ActiveSpell(int i,int id)=>Planned(i)&&plans[i].Spell==id&&TickIndex<plans[i].Until;
        internal bool SpellImmune(int i)=>ActiveSpell(i,10);
        internal bool SpellSprinting(int i)=>ActiveSpell(i,3);
        private float PlanRate(int i)=>Planned(i)?plans[i].Rate+(ActiveSpell(i,2)?rules.fury:0f):0f;
        private float PlanHaste(int i)=>FieldHaste(i)*(SpellSprinting(i)?1f+rules.sprint:Planned(i)&&plans[i].VeilUntil>TickIndex?1f+rules.sprint*.5f:1f);
        private bool Blessing(int i,int kind)=>Planned(i)&&plans[i].Blessing==kind&&hp[i]>0f&&TickIndex>=SecondsToTicks(rules.roam_unlock);
        private bool InGroup(int a,int b,float radius)=>hp[b]>0&&motion.HeroAt(a).Spec.Team==motion.HeroAt(b).Spec.Team&&
            Vector2.DistanceSquared(motion.HeroAt(a).Position,motion.HeroAt(b).Position)<=radius*radius;
        private float PlanDefense(int i,int observer=-1)
        {
            if(!Planned(i))return 1f;
            float factor=PlanArmor(plans[i].Defense);
            if(ActiveSpell(i,7))factor*=1f-rules.guard;
            for(int j=0;j<plans.Length;j++)
                if(Blessing(j,0)&&InGroup(j,i,rules.roam_radius)&&(observer<0||CanSeeHero(observer,j)))
                    return factor*(1f-rules.ward);
            return factor;
        }
        public int BattleSpell(int seat)=>Planned(seat)?plans[seat].Spell:
            PositionRole(seat)==ArenaRole.Jungle&&Neutrals?.RetributionEnabled==true?0:-1;
        public uint SpellReady(int seat)=>BattleSpell(seat)==0?Neutrals?.RetributionReadyAt(seat)??0:
            Planned(seat)?plans[seat].Ready:0;
        internal float SpellCooldownSeconds(int seat)
        {
            int spell=BattleSpell(seat);
            return spell==0?Neutrals?.RetributionRules.retribution_cooldown_sec??0f:
                spell>0?rules.cooldown[spell]:0f;
        }
        internal SkillUpgradeState.Choice AutomaticUpgrade(int seat)=>
            Upgrades!=null&&economyRoles!=null&&(uint)seat<(uint)economyRoles.Length?
                Upgrades.AutomaticChoice(economyRoles[seat]):SkillUpgradeState.Choice.None;
        internal KitSkill? UpgradeSkill(int seat,int slot)=>
            (uint)seat<(uint)rosterKits.Length && (uint)slot<3?
                rosterKits[seat].Spec?.skills[slot]:null;
        public uint RegenReady(int seat)=>Planned(seat)?plans[seat].RegenAt:uint.MaxValue;
        public uint VeilReady(int seat)=>Planned(seat)&&plans[seat].Blessing==1?
            Math.Max(plans[seat].RoamAt,SecondsToTicks(rules.roam_unlock)):uint.MaxValue;
        private bool MayCastExtra(int i)=>Planned(i)&&!Ended&&hp[i]>0f&&recall?.Active(i)!=true&&
            !IsSuppressed(i)&&!ActiveSpell(i,8);

        internal enum UtilityBlock { None, Busy, Cooldown, Control, FullHealth, OutOfRange, Obstacle, Shield, NoAnchor }
        internal UtilityBlock RegenBlock(int i)
        {
            if(!MayCastExtra(i))return UtilityBlock.Busy;
            if(TickIndex<plans[i].RegenAt)return UtilityBlock.Cooldown;
            if(RecallBlocked(i,TickIndex))return UtilityBlock.Control;
            return hp[i]>=MaxHealth(i)?UtilityBlock.FullHealth:UtilityBlock.None;
        }
        internal UtilityBlock VeilBlock(int i)
        {
            if(!MayCastExtra(i)||!UsesTeamVision||VeilReady(i)==uint.MaxValue)return UtilityBlock.Busy;
            if(TickIndex<VeilReady(i))return UtilityBlock.Cooldown;
            return RecallBlocked(i,TickIndex)?UtilityBlock.Control:UtilityBlock.None;
        }
        public bool TryRegenerate(int i)
        {
            if(RegenBlock(i)!=UtilityBlock.None)return false;
            plans[i].RegenAt=TickIndex+SecondsToTicks(rules.regen_cooldown);
            plans[i].RegenUntil=TickIndex+SecondsToTicks(rules.regen_duration);
            RecordLocalReplayAction(ReplayActionKind.Regenerate,i);
            return true;
        }
        public bool TryGroupVeil(int i)
        {
            if(VeilBlock(i)!=UtilityBlock.None)return false;
            for(int j=0;j<plans.Length;j++)
                if(InGroup(i,j,rules.roam_radius))
                {
                    plans[j].VeilUntil=TickIndex+SecondsToTicks(rules.veil_sec);
                    OpenVeil(j,rules.veil_sec);
                }
            plans[i].RoamAt=TickIndex+SecondsToTicks(rules.veil_cd);
            RecordLocalReplayAction(ReplayActionKind.Cloak,i);
            return true;
        }
        private void RestoreFromPlan(int i,int ally,float fraction)
        {
            float before=hp[ally];
            hp[ally]=Math.Min(MaxHealth(ally),before+MaxHealth(ally)*fraction*HealRate(ally));
            AuditHealing(i,ally,hp[ally]-before);
            if(hp[ally]>before)SupportCredit(i,ally);
        }
        private void GrantFavor(int i,int ally)
        {
            if(i==ally||!Blessing(i,2)||TickIndex<plans[i].RoamAt)return;
            int recipient=-1;
            float lowest=1f;
            for(int j=0;j<plans.Length;j++)
                if(i!=j&&InGroup(i,j,rules.roam_radius)&&hp[j]/MaxHealth(j)<lowest)
                {lowest=hp[j]/MaxHealth(j);recipient=j;}
            if(recipient<0)return;
            plans[i].RoamAt=TickIndex+SecondsToTicks(rules.favor_cd);
            RestoreFromPlan(i,recipient,rules.favor);
        }
        private void ClearSpellControl(int i,bool all)
        {
            slowUntil[i]=0;
            Neutrals?.ClearOrangeSlow(i);
            if(all){blockActionUntil[i]=0;controls?.Clear(i);}
            if(i>=rosterKits.Length)return;
            var kit=rosterKits[i];
            kit.Slows.Clear();kit.Slowed=0;
            if(all){kit.Rooted=kit.Taunted=0;kit.Taunter=-1;}
        }
        // Channel to an allied unit or tower along the selected lane. Revalidate
        // the original object at completion so a destroyed anchor cannot be used.
        private int FindArrival(int i)
        {
            if(Lanes==null)return 0;
            var actor=motion.HeroAt(i);
            int team=actor.Spec.Team, route=ArenaRoles.Route(mapRoles[i]), anchor=0;
            float best=0f;
            void Offer(Vector2 point,int id)
            {
                float projection=Vector2.Dot(point-actor.Position,Direction(Vector2.Zero,actor.Facing));
                if(projection>best){best=projection;anchor=id;}
            }
            var board=Lanes.Objectives;
            for(int j=0;j<board.BuildingCount;j++)
            {
                var b=board.BuildingAt(j);
                if(b.Team==team&&b.Health>0&&!b.IsCore&&b.Route==route)Offer(b.Position,-1-j);
            }
            foreach(var c in Lanes.Creeps)
                if(c.Health>0&&c.Team==team&&c.Route==route)Offer(c.Position,c.Id+1);
            return anchor;
        }
        private void FinishArrival(int i,int id)
        {
            if(Lanes==null||id==0)return;
            var actor=motion.HeroAt(i);
            Vector2? point=null;
            if(id<0)
            {
                var b=Lanes.Objectives.BuildingAt(-id-1);
                if(b.Health>0&&b.Team==actor.Spec.Team)point=b.Position;
            }
            else foreach(var c in Lanes.Creeps)
                if(c.Id==id-1&&c.Health>0&&c.Team==actor.Spec.Team){point=c.Position;break;}
            if(point==null)return;
            var delta=point.Value-actor.Position;
            if(delta.Length()<=rules.push)return;
            motion.DashHero(i,Vector2.Normalize(delta),delta.Length()-rules.push,MapMotion.AbilityTravel.Teleport);
            motion.ResetBotSteering(i);
        }
        // A preview never applies effects, reserves a target or starts a cooldown.
        // PreferredFoe applies team vision before any obstacle test.
        internal UtilityBlock SpellBlock(int i)=>SpellBlock(i,out _,out _);
        private UtilityBlock SpellBlock(int i,out int target,out int destination)
        {
            target=-1;destination=0;
            int id=BattleSpell(i);
            if(id<0||Ended||hp[i]<=0f||recall?.Active(i)==true)return UtilityBlock.Busy;
            if(TickIndex<SpellReady(i))return UtilityBlock.Cooldown;
            // Retribution resolves against neutral objectives and lane units at release.
            if(id==0)return TickIndex<blockActionUntil[i]||KitTaunter(i,TickIndex)>=0?
                UtilityBlock.Control:UtilityBlock.None;
            if(!MayCastExtra(i))return UtilityBlock.Busy;
            if(id!=10&&RecallBlocked(i,TickIndex))return UtilityBlock.Control;
            if(id!=10&&KitCasting(i,TickIndex))return UtilityBlock.Busy;
            var actor=motion.HeroAt(i);
            switch(id)
            {
                case 1:
                case 9:
                    target=PreferredFoe(i,id==1?rules.shot_range:rules.radius);
                    if(target<0)return UtilityBlock.OutOfRange;
                    if(!motion.ClearSight(actor.Position,motion.HeroAt(target).Position))return UtilityBlock.Obstacle;
                    break;
                case 5:
                    if(ActiveSkillShield(i)>=MaxHealth(i)*rules.aegis)return UtilityBlock.Shield;
                    break;
                case 8:
                    destination=FindArrival(i);
                    if(destination==0)return UtilityBlock.NoAnchor;
                    break;
                case 11:
                    var direction=Direction(Vector2.Zero,actor.Facing);
                    if(motion.DashDestination(i,direction,rules.dash,MapMotion.AbilityTravel.Teleport)==actor.Position)
                        return UtilityBlock.Obstacle;
                    break;
            }
            return UtilityBlock.None;
        }
        public bool TryBattleSpell(int i)
        {
            if(BattleSpell(i)==0)return TryRetribution(i);
            if(SpellBlock(i,out int target,out int destination)!=UtilityBlock.None)return false;
            ref var p=ref plans[i];
            int id=p.Spell;
            var actor=motion.HeroAt(i);
            int team=actor.Spec.Team;
            uint end=TickIndex+SecondsToTicks(rules.duration[id]);
            switch(id)
            {
                case 1:
                case 9:
                    var enemy=motion.HeroAt(target);
                    if(id==1)
                    {
                        var delta=enemy.Position-actor.Position;
                        if(delta.Length()<=rules.radius&&!SpellImmune(target))
                            motion.ForceHero(target,Direction(delta,actor.Facing),rules.push);
                        Damage(target,rules.shot_damage+PlanAttack(i),team,source:i,spellMagic:true);
                    }
                    else Damage(target,rules.finish+rules.missing*(MaxHealth(target)-hp[target]),team,source:i,pure:true);
                    break;
                case 2: break;
                case 3: ClearSpellControl(i,false);break;
                case 4: p.NextPulse=TickIndex;break;
                case 5:
                    float barrier=MaxHealth(i)*rules.aegis;
                    shields[i]=barrier;
                    shieldUntil[i]=end;
                    AuditShield(i,i);break;
                case 6:
                    for(int j=0;j<plans.Length;j++)
                    {
                        var h=motion.HeroAt(j);
                        if(hp[j]<=0||h.Spec.Team==team||SpellImmune(j)||
                            Vector2.Distance(h.Position,actor.Position)>rules.radius+h.Spec.BodyRadius)continue;
                        uint prior=blockActionUntil[j];
                        uint covered=ReviewControlUntil(j);
                        uint stop=TickIndex+SkillTiming.Ticks(ScaleControl(rules.duration[id],HardControlFactor(j)))+1;
                        blockActionUntil[j]=Math.Max(stop,prior);
                        ConfirmControl(i,j,prior);
                        AuditControl(i,prior,blockActionUntil[j]);
                        ObserveReviewControl(i,j,covered);
                        if(j<rosterKits.Length&&!SpellSprinting(j))rosterKits[j].SlowUntil(TickIndex,1f-rules.sprint,stop+MatchMotion.TickRate);
                    }
                    break;
                case 7: break;
                case 8:
                    p.Destination=destination;
                    break;
                case 10: ClearSpellControl(i,true);break;
                case 11:
                    var dir=Direction(Vector2.Zero,actor.Facing);
                    motion.DashHero(i,dir,rules.dash,MapMotion.AbilityTravel.Teleport);
                    break;
                default:return false;
            }
            p.Ready=TickIndex+SecondsToTicks(rules.cooldown[id]);
            p.Until=hp[i]>0?end:0;
            BreakVeil(i,-3);
            RecordLocalReplayAction(ReplayActionKind.Spell,i);
            return true;
        }

        private bool TryBotBattleSpell(int i)
        {
            if(!MayCastExtra(i)||KitCasting(i,TickIndex))return false;
            float health=hp[i]/MaxHealth(i);
            if(health<.65f&&TickIndex>=heroCombatUntil[i]&&!AtFountain(i)&&TryRegenerate(i))return true;
            if(TickIndex<plans[i].Ready||plans[i].Spell==0)return false;
            int enemy=Target(i,Math.Max(attacks[i].Range,rules.radius),out float distance);
            bool use=plans[i].Spell switch
            {
                2=>enemy>=0&&distance<=attacks[i].Range,
                4=>enemy>=0&&health<.8f,
                7=>enemy>=0&&health<.7f&&TickIndex<heroCombatUntil[i],
                11=>enemy>=0&&health<.35f&&Vector2.Dot(motion.HeroAt(i).Position-motion.HeroAt(enemy).Position,
                    Direction(Vector2.Zero,motion.HeroAt(i).Facing))>0f,
                _=>false
            };
            return use&&TryBattleSpell(i);
        }

        private void TickPlans()
        {
            UpdateField();
            for(int i=0;i<plans.Length;i++)
            {
                if(hp[i]<=0f)continue;
                ref var p=ref plans[i];
                UpdateReserve(i);
                var pos=motion.HeroAt(i).Position;
                if(Blessing(i,3))p.Travel=Math.Min(rules.hunt_travel,p.Travel+Math.Min(rules.pace,Vector2.Distance(pos,p.Last)));
                p.Last=pos;
                if(p.Destination!=0)
                {
                    if(RecallBlocked(i,TickIndex)||recall?.Active(i)==true){p.Destination=0;p.Until=0;}
                    else if(TickIndex>=p.Until){FinishArrival(i,p.Destination);p.Destination=0;}
                }
                if(p.RegenUntil!=0&&TickIndex<=p.RegenUntil)
                    RestoreFromPlan(i,i,rules.regeneration/SecondsToTicks(rules.regen_duration));
                if(p.Spell==4&&TickIndex<=p.Until&&p.Until!=0&&TickIndex>=p.NextPulse)
                {
                    p.NextPulse=TickIndex+MatchMotion.TickRate;
                    for(int j=0;j<plans.Length;j++)if(InGroup(i,j,rules.radius))
                    {RestoreFromPlan(i,j,rules.pulse);GrantFavor(i,j);}
                }
            }
        }
        private float RoamStrike(int i,int target)
        {
            if(!Blessing(i,3)||plans[i].Travel<rules.hunt_travel)return 0f;
            plans[i].Travel=0;
            return (MaxHealth(target)-hp[target])*rules.hunt_bonus;
        }
        private void PlanHit(int target,int source,float amount,bool reflected)
        {
            if(!Planned(target)||amount<=0f)return;
            ref var p=ref plans[target];
            if(source>=0||hp[target]<=0f)p.RegenUntil=0;
            if(p.VeilUntil>TickIndex){p.VeilUntil=0;BreakVeil(target,-3);}
            bool returnHit=!reflected&&source>=0&&source!=target&&ActiveSpell(target,7);
            if(hp[target]<=0f){p.Until=p.NextPulse=0;p.Destination=0;p.Travel=0;}
            if(returnHit)Damage(source,amount*rules.retort,motion.HeroAt(target).Spec.Team,source:target,reflected:true,spellMagic:true);
        }
        private void SupportCredit(int i,int ally)
        {
            if(i!=ally&&Planned(i)&&hp[ally]>0f)tally?.Support(ally,i,TickIndex);
        }
        private void WritePlanState(BinaryWriter w,int i)
        {
            WriteReserve(w,i);
            w.Write((int)GetTargetPriority(i));
            w.Write(Planned(i));
            if(!Planned(i))return;
            ref var p=ref plans[i];
            w.Write(p.Plan.Code);w.Write(p.Spell);w.Write(p.Destination);w.Write(p.Blessing);
            w.Write(p.Ready);w.Write(p.Until);w.Write(p.NextPulse);w.Write(p.RegenAt);w.Write(p.RegenUntil);
            w.Write(p.VeilUntil);w.Write(p.RoamAt);w.Write(p.Travel);w.Write(p.Last.X);w.Write(p.Last.Y);
        }
    }
}
