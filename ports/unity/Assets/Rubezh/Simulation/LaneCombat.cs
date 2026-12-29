using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Offline integration of the lane rules. Data classes map the original JSON keys.
    public sealed partial class LaneCombat
    {
        public enum CreepKind { Melee, Ranged, Siege, Enhanced, EnhancedMelee, EnhancedRanged, Lord, Summon, Escort, Companion }
        [Serializable] public sealed class CreepKindRules
        {
            public float hp_mult=1f, damage_mult=1f, range_mult=1f, cooldown_mult=1f;
            public float tower_damage_mult=1f, gold_mult=1f, xp_mult=1f;
            internal bool Valid(float maxHp=8f)
            {
                if(!(hp_mult>0f&&hp_mult<=maxHp))return false;
                foreach(float v in new[]{damage_mult,range_mult,cooldown_mult,tower_damage_mult,gold_mult,xp_mult})
                    if(!(v>0f&&v<=8f))return false;
                return true;
            }
        }
        [Serializable] public sealed class CreepData
        {
            public bool enabled;
            public int per_wave;
            public float[] lanes = Array.Empty<float>();
            public float first_wave_sec, wave_interval_sec, wave_gap_x, spawn_offset, lane_spawn_frac;
            public float hp_max, late_start_sec, late_per_min_frac, late_max_mult;
            public float move_speed, body_radius, attack_range, attack_damage, attack_cooldown, aggro_range;
            public float side_speed_mult=1f,march_from_sec,march_per_min_frac,march_max_mult=1f;
            public CreepKindRules? melee,ranged,siege,enhanced,enhanced_melee,enhanced_ranged,lord;
            public float lord_body_radius,lord_move_speed,lord_spawn_lead,lord_charge_fraction,lord_charge_reach;
            public float lord_evolved_charge_fraction,lord_evolved_hp_mult,lord_evolved_damage_mult;
            public float lord_evolved_defense_base,lord_evolved_defense_per_ally,lord_evolved_defense_radius;
            public float mid_regular_until_sec;
            public float lane_bonus_until_sec, gold_lane_siege_mult, exp_lane_siege_mult;
            public float exp_boost_from_sec, exp_boost_until_sec, exp_boost_mult;
            public float pursuit_extra; // authored lane corridor, not unrestricted jungle chase
            public float nearby_gold_fraction,nearby_gold_share_bonus;
        }

        [Serializable] public sealed class DefenseData
        {
            public bool gates;
            public float hp_max, attack_range, attack_damage, attack_cooldown, creep_damage_mult;
            public float vision_range;
            public float fortify_radius, hero_damage_mult_without_creeps, early_guard_sec, early_guard_mult;
            public float hero_ramp_per_hit, hero_ramp_max=1f;
            public float repair_delay_sec,repair_interval_sec,repair_fraction;
            public float outer_shield_sec,outer_shield_hp,shield_gold_per_damage;
            public float inner_guard_before_sec,inner_guard_duration_sec,inner_guard_damage_mult=1f;
            public float base_ward_before_sec,base_ward_damage_fraction,base_ward_knockback,base_ward_lord_damage_fraction;
        }

        public sealed partial class Creep
        {
            public int Id { get; }
            public int Team { get; }
            public Vector2 Facing { get; internal set; }
            public uint AttackTick { get; internal set; }
            public Vector2 AttackPoint {get;internal set;}
            public int AttackHero {get;internal set;}=-1;
            public float Lane { get; }
            internal int Route { get; }
            public Vector2 Position { get; internal set; }
            public float Health { get; internal set; }
            public float MaxHealth { get; }
            public CreepKind Kind { get; }
            public bool Super=>Kind==CreepKind.Enhanced||Kind==CreepKind.EnhancedMelee||Kind==CreepKind.EnhancedRanged;
            public bool IsLord=>Kind==CreepKind.Lord;
            public bool IsSummon=>Kind==CreepKind.Summon;
            public int SummonOwner {get;}=-1;
            public uint SummonExpiresAt {get;}
            public float SummonSight {get;}
            internal float SummonDamage,SummonLeash;
            internal MapMotion.BotDetour? SummonDetour;
            public bool LordEvolved {get;}
            public bool LordChargeUsed {get;internal set;}
            public uint LordChargeTick {get;internal set;}
            public bool RangedAttack=>Kind is CreepKind.Ranged or CreepKind.EnhancedRanged or CreepKind.Siege or CreepKind.Enhanced or CreepKind.Summon;
            public float BodyRadius {get;}
            public float MoveSpeed {get;internal set;}
            public float AttackRange { get; }
            internal readonly float GoldMultiplier, XpMultiplier, AttackCooldown, TowerDamageMultiplier;
            public readonly bool Empowered, Banner;
            internal readonly float DamageMultiplier;
            internal uint NextAttack, StunnedUntil;
            internal int LastHitHero = -1;

            internal Creep(int id, LaneObjectives.WaveSpawn spawn, CreepData config,
                CreepKind kind, CreepKindRules? rules, float goldMultiplier, float xpMultiplier,
                float healthMultiplier=1f,bool empowered=false,bool banner=false,bool lordEvolved=false)
            {
                Id = id; Team = spawn.Team; Lane = spawn.Lane; Route = spawn.Route; Position = spawn.Position;
                Facing = Team == 0 ? Vector2.UnitY : -Vector2.UnitY;
                Kind=kind;LordEvolved=kind==CreepKind.Lord&&lordEvolved;BodyRadius=kind==CreepKind.Lord?config.lord_body_radius:config.body_radius;
                MoveSpeed=kind==CreepKind.Lord?config.lord_move_speed:config.move_speed;
                Health=MaxHealth=spawn.Health*healthMultiplier*(rules?.hp_mult??1f)*(LordEvolved?config.lord_evolved_hp_mult:1f);
                DamageMultiplier=spawn.DamageMultiplier*(rules?.damage_mult??1f)*(LordEvolved?config.lord_evolved_damage_mult:1f);
                AttackRange=config.attack_range*(rules?.range_mult??1f);
                AttackCooldown=config.attack_cooldown*(rules?.cooldown_mult??1f);
                TowerDamageMultiplier=rules?.tower_damage_mult??1f;
                GoldMultiplier=goldMultiplier*(rules?.gold_mult??1f);
                XpMultiplier=xpMultiplier*(rules?.xp_mult??1f);
                Empowered = empowered; Banner = banner;
            }
            internal Creep(int id,int owner,int team,int route,float lane,Vector2 position,uint expires,OfflineSkirmish.KitSkill skill)
            {
                Id=id;SummonOwner=owner;Team=team;Route=route;Lane=lane;Position=position;SummonExpiresAt=expires;
                Facing=team==0?Vector2.UnitY:-Vector2.UnitY;Kind=CreepKind.Summon;
                Health=MaxHealth=skill.map_summon_hp;BodyRadius=skill.map_summon_body;MoveSpeed=skill.map_summon_speed;
                AttackRange=skill.map_summon_range;AttackCooldown=skill.map_summon_cooldown;
                SummonDamage=skill.map_summon_damage;SummonSight=skill.map_summon_sight;SummonLeash=skill.map_summon_leash;
                DamageMultiplier=1f;TowerDamageMultiplier=0f;GoldMultiplier=XpMultiplier=0f;
                SummonDetour=new MapMotion.BotDetour();
            }
        }

        public LaneObjectives Objectives { get; }
        public IReadOnlyList<Creep> Creeps => creeps;
        private readonly CreepData cfg;
        private readonly DefenseData tower, core;
        private readonly float coreZ;
        private readonly ArenaRoute[] routes;
        internal bool HasThreeRoutes => routes.Length == 3;
        private readonly float[] laneOffsets;
        private readonly uint marchStart;
        private bool FullFormation=>HasThreeRoutes&&cfg.melee!=null;
        internal float FirstWaveSeconds=>cfg.first_wave_sec;

        // Both teams accelerate together. Derive the speed from the clock
        // so older waves cannot compound bonuses or lag behind new arrivals.
        private float SlotLead(int count,int slot)=>3.2f+(count-1-slot)*cfg.wave_gap_x;
        public uint NextWaveAfter(uint now)
        {
            uint first=SkillTiming.Ticks(FirstWaveSeconds),interval=SkillTiming.Ticks(cfg.wave_interval_sec);
            if(!cfg.enabled||interval==0)return 0;
            return now<first?first:first+((now-first)/interval+1)*interval;
        }
        public (uint Spawn,uint Arrival,int Size,bool Super) ForecastWave(int team,int route,Vector2 point,uint now)
        {
            uint birth=NextWaveAfter(now);
            if(birth==0||(uint)team>=2||(uint)route>=routes.Length)return default;
            int count=WaveSize(route,birth);
            float distance=Math.Max(0,routes[route].TeamProgress(team,point)-SlotLead(count,0));
            uint tick=birth,minute=60*MatchMotion.TickRate;
            // Integrate speed steps without simulating contacts or querying fog.
            while(distance>.0001f)
            {
                float speed=MarchSpeed(route,tick);
                if(speed<=0)return default;
                uint ticks=(uint)Math.Ceiling(distance*MatchMotion.TickRate/speed-.00001f);
                uint step=tick<marchStart?marchStart:tick+minute-(tick-marchStart)%minute;
                if(tick+ticks<=step){tick+=ticks;break;}
                distance-=(step-tick)*speed/MatchMotion.TickRate;tick=step;
            }
            return(birth,tick,count,Objectives.LaneBreached(1-team,route));
        }

        internal float MarchSpeed(int route,uint tick)
        {
            if(!FullFormation)return cfg.move_speed;
            float speed=cfg.move_speed*(LaneRole(route)==ArenaRole.Mid?1f:cfg.side_speed_mult);
            if(tick<marchStart)return speed;
            uint steps=1+(tick-marchStart)/(60u*MatchMotion.TickRate);
            return speed*Math.Min(cfg.march_max_mult,1f+steps*cfg.march_per_min_frac);
        }
        internal int WaveSize(int route,uint tick)=>FullFormation&&LaneRole(route)==ArenaRole.Mid&&
            tick/(float)MatchMotion.TickRate<cfg.mid_regular_until_sec?4:cfg.per_wave;
        public static ArenaRole LaneRole(int route)=>route==ArenaRoles.Route(ArenaRole.Exp)?ArenaRole.Exp:
            route==ArenaRoles.Route(ArenaRole.Gold)?ArenaRole.Gold:
            route==ArenaRoles.Route(ArenaRole.Mid)?ArenaRole.Mid:throw new ArgumentOutOfRangeException(nameof(route));
        internal (float Gold,float Xp) LaneReward(int route,CreepKind kind,uint spawnTick)
        {
            if(!FullFormation||(kind!=CreepKind.Siege&&kind!=CreepKind.Enhanced))return (1f,1f);
            float seconds=spawnTick/(float)MatchMotion.TickRate;
            if(seconds>=cfg.lane_bonus_until_sec)return (1f,1f);
            return LaneRole(route) switch
            {
                ArenaRole.Gold=>(cfg.gold_lane_siege_mult,1f),
                ArenaRole.Exp=>(1f,seconds>=cfg.exp_boost_from_sec&&seconds<cfg.exp_boost_until_sec?
                    cfg.exp_boost_mult:cfg.exp_lane_siege_mult),
                _=>(1f,1f)
            };
        }
        private CreepKind SpawnKind(int team,int route,int slot,uint tick)
        {
            if(!FullFormation)return CreepKind.Melee;
            bool super=Objectives.LaneBreached(1-team,route);
            if(slot==0)return super?CreepKind.EnhancedMelee:CreepKind.Melee;
            if(slot==1||WaveSize(route,tick)==4)return super?CreepKind.EnhancedRanged:CreepKind.Ranged;
            return super?CreepKind.Enhanced:CreepKind.Siege;
        }
        private CreepKindRules? RulesFor(CreepKind kind)=>!FullFormation?null:kind switch
        {CreepKind.Melee=>cfg.melee,CreepKind.Ranged=>cfg.ranged,CreepKind.Siege=>cfg.siege,
            CreepKind.EnhancedMelee=>cfg.enhanced_melee,CreepKind.EnhancedRanged=>cfg.enhanced_ranged,CreepKind.Lord=>cfg.lord,_=>cfg.enhanced};

        private readonly float[] radii;
        private readonly uint[] nextDefense;
        private readonly bool[] towerRewarded;
        private readonly int[] lastHero, repeatedHits, defenseHero,pendingRetaliation;
        private readonly Creep?[] defenseCreep;
        private readonly DefenseImpact[] defenseImpacts;
        private DefenseImpact[,]? projectedFire;
        internal void TrackProjectedShots() => projectedFire=new DefenseImpact[2,Objectives.BuildingCount];
        private readonly struct DefenseImpact
        {
            internal readonly uint Tick;
            internal readonly Vector2 Point;
            internal readonly int Hero,Team;
            internal readonly float Radius;
            internal DefenseImpact(uint tick,Vector2 point,int hero,int team,float radius)
            {Tick=tick;Point=point;Hero=hero;Team=team;Radius=radius;}
        }
        internal int DefenseHeroTarget(int index)=>defenseHero[index];

        // Only the local hero's threat status is suitable for the HUD. Never
        // return another occupant or expose the target of an unseen tower.
        public bool TryLocalTowerThreat(int index, OfflineSkirmish sim, int hero,
            out float reach, out bool focused)
        {
            reach=0f; focused=false;
            if(!ReferenceEquals(sim.Lanes,this)||hero<0||hero>=sim.PlayerCount||
                index<0||index>=Objectives.BuildingCount)return false;
            var b=Objectives.BuildingAt(index);
            var frame=sim.PlayerAt(hero);
            var defense=b.IsCore?core:tower;
            if(b.Health<=0f||!frame.Alive||frame.Hero.Spec.Team!=sim.LocalTeam||
                b.Team==sim.LocalTeam||defense.attack_range<=0f||defense.attack_damage<=0f)return false;
            if(sim.UsesTeamVision&&!sim.CanSeePoint(sim.LocalTeam,b.Position,radii[index]))return false;
            reach=defense.attack_range+frame.Hero.Spec.BodyRadius;
            focused=defenseHero[index]==hero&&Edge(b.Position,frame.Hero.Position,frame.Hero.Spec.BodyRadius)<=defense.attack_range;
            return true;
        }

        // The already acquired lock is the victim's own information, even
        // when an allied wave would normally protect it from initial aggro.
        private DefenseData DefenseAt(int index)=>Objectives.BuildingAt(index).IsCore?core:tower;
        internal uint DefenseCycle(int index)=>Delay(DefenseAt(index).attack_cooldown);
        internal float DefenseReach(int index)=>DefenseAt(index).attack_range;
        internal float TowerReach=>tower.attack_range;
        internal int FocusedTower(int hero,MatchMotion.HeroState actor)
        {
            if(hero<0)return -1;
            for(int j=0;j<defenseHero.Length;j++)
            {
                if(defenseHero[j]!=hero)continue;
                var b=Objectives.BuildingAt(j);
                if(b.Health>0f&&b.Team!=actor.Spec.Team&&
                    Edge(b.Position,actor.Position,actor.Spec.BodyRadius)<=DefenseReach(j))return j;
            }
            return -1;
        }
        internal int DefenseCreepTarget(int index)=>defenseCreep[index]?.Id??-1;
        internal void WriteDefenseState(System.IO.BinaryWriter writer,int index)
        {
            writer.Write(Objectives.CoreRepairAt(index));
            writer.Write(nextDefense[index]);
            writer.Write(lastHero[index]);
            writer.Write(repeatedHits[index]);
            writer.Write(pendingRetaliation[index]);
            writer.Write(towerRewarded[index]);
        }
        private bool WitnessedShot(int index,OfflineSkirmish match,int team,DefenseImpact shot)
        {
            var b=Objectives.BuildingAt(index);
            if(shot.Tick==0 || shot.Tick>match.TickIndex || match.TickIndex-shot.Tick>9 || b.Health<=0f)return false;
            if(!match.UsesTeamVision)return true;
            if(b.Team!=team && !match.CanSeePoint(team,b.Position,radii[index]))return false;
            return shot.Team==team || (shot.Hero>=0 ? match.CanSeeHero(team,shot.Hero) :
                match.CanSeePoint(team,shot.Point,shot.Radius));
        }

        public bool TryDefenseImpact(int index,out uint tick,out Vector2 point)
        {
            tick=0;point=default;
            var shot=defenseImpacts[index];
            if(deathPresentation==null || !WitnessedShot(index,deathPresentation,deathTeam,shot))return false;
            tick=shot.Tick;point=shot.Point;return true;
        }

        // Per-team memory is established at fire time and checked again at
        // delivery. The packet carries only a flash time, never an aim point.
        internal uint VisibleShot(int index,OfflineSkirmish match,int team)
        {
            if(projectedFire==null)return 0;
            var shot=projectedFire[team,index];
            return WitnessedShot(index,match,team,shot)?shot.Tick:0;
        }

        private void RecordDefenseImpact(int index,OfflineSkirmish match,Vector2 point,int hero,int targetTeam,float radius=0f)
        {
            if(deathPresentation==null && projectedFire==null)return;
            var shot=new DefenseImpact(match.TickIndex,point,hero,targetTeam,radius);
            if(deathPresentation!=null && WitnessedShot(index,match,deathTeam,shot))
                defenseImpacts[index]=shot;
            if(projectedFire!=null)
                for(int team=0;team<2;team++)
                    if(WitnessedShot(index,match,team,shot))projectedFire[team,index]=shot;
        }
        private bool ValidDefenseHero(OfflineSkirmish sim,int team,Vector2 origin,float range,int hero)
        {
            if(hero<0)return false;
            var p=sim.PlayerAt(hero);
            return p.Alive&&p.Hero.Spec.Team!=team&&Edge(origin,p.Hero.Position,p.Hero.Spec.BodyRadius)<=range&&sim.CanSeeHero(team,hero);
        }
        private bool ValidDefenseCreep(OfflineSkirmish sim,int team,Vector2 origin,float range,Creep? creep)=>
            creep!=null&&creep.Team!=team&&creep.Health>0f&&Edge(origin,creep.Position,creep.BodyRadius)<=range&&
            (!sim.UsesTeamVision||sim.CanSeePoint(team,creep.Position,creep.BodyRadius));
        // Trigger only on actual effective hostile hero damage, never on a cast
        // or invisible target location. Retaliation interrupts a minion lock.
        internal void Retaliate(OfflineSkirmish sim,int attacker,int victim)
        {
            if(attacker<0||attacker==victim)return;
            var target=sim.PlayerAt(victim);
            for(int i=0;i<Objectives.BuildingCount;i++)
            {
                var b=Objectives.BuildingAt(i);var d=b.IsCore?core:tower;
                if(d.attack_range<=0f||d.attack_damage<=0f||b.Health<=0f||b.Team!=target.Hero.Spec.Team||
                    Edge(b.Position,target.Hero.Position,target.Hero.Spec.BodyRadius)>d.attack_range)continue;
                var source=sim.PlayerAt(attacker);
                if(!source.Alive||source.Hero.Spec.Team==b.Team||
                    Edge(b.Position,source.Hero.Position,source.Hero.Spec.BodyRadius)>d.attack_range)continue;
                // The offensive action may reveal its caster later in the same
                // tick. Resolve only after the actual hero visibility update.
                if(pendingRetaliation[i]<0||
                    (!ValidDefenseHero(sim,b.Team,b.Position,d.attack_range,pendingRetaliation[i])&&
                     ValidDefenseHero(sim,b.Team,b.Position,d.attack_range,attacker)))pendingRetaliation[i]=attacker;
            }
        }
        private int lastId;
        private readonly List<Creep> creeps = new List<Creep>();
        private int activeSummons;
        // Bounded presentation-only lethal hit witness, no allocations or
        // visibility scans in headless matches with presentation disabled.
        private OfflineSkirmish? deathPresentation;
        private int deathTeam=-1;
        private List<(int Id,int Team,uint Tick,Vector2 Point,float Radius)>? creepDeathCues;
        internal void EnableCreepDeathPresentation(OfflineSkirmish match,int team)
        {
            deathPresentation=match;deathTeam=team;
            if(creepDeathCues==null)creepDeathCues=new List<(int,int,uint,Vector2,float)>(32);
            else creepDeathCues.Clear();
        }
        internal bool TryCreepDeathCue(int id,out Vector2 point)
        {
            point=default;
            if(deathPresentation==null || creepDeathCues==null)return false;
            foreach(var cue in creepDeathCues)
            {
                if(cue.Id!=id || deathPresentation.TickIndex-cue.Tick>MatchMotion.TickRate*2)continue;
                if(cue.Team!=deathTeam && deathPresentation.UsesTeamVision &&
                    !deathPresentation.CanSeePoint(deathTeam,cue.Point,cue.Radius))return false;
                point=cue.Point;return true;
            }
            return false;
        }

        private readonly List<Creep> activeBanners = new List<Creep>(2);
        private readonly List<LaneObjectives.WaveSpawn> wave = new List<LaneObjectives.WaveSpawn>();

        public LaneCombat(IReadOnlyList<LaneObjectives.Building> buildings, IReadOnlyList<float> bodyRadii,
            CreepData cfg, DefenseData tower, DefenseData core, float coreZ, ArenaRoute[]? routeLayout = null)
        {
            if (buildings.Count != bodyRadii.Count) throw new ArgumentException("Missing structure radii.");
            if(!(tower.vision_range>=0f && tower.vision_range<=120f) ||
               !(core.vision_range>=0f && core.vision_range<=120f))throw new ArgumentException("Invalid structure vision range.");
            this.cfg = cfg; this.tower = tower; this.core = core; this.coreZ = coreZ;
            routes = routeLayout == null ? Array.Empty<ArenaRoute>() : ArenaRoute.ValidateThree(routeLayout);
            laneOffsets=HasThreeRoutes?Array.ConvertAll(routes,r=>r.lane):cfg.lanes;
            foreach(var defense in new[]{tower,core})
                if(!(defense.hero_ramp_per_hit>=0f&&defense.hero_ramp_per_hit<=2f&&
                     defense.hero_ramp_max>=1f&&defense.hero_ramp_max<=5f&&
                     defense.fortify_radius>=0f&&defense.fortify_radius<=120f&&
                     defense.hero_damage_mult_without_creeps>=0f&&defense.hero_damage_mult_without_creeps<=1f))
                    throw new ArgumentException("Invalid structure fire or wave protection rules.");
            if (HasThreeRoutes)
            {
                if((FullFormation||cfg.per_wave>=3)&&(cfg.per_wave!=3||cfg.melee?.Valid()!=true||cfg.ranged?.Valid()!=true||
                    cfg.siege?.Valid()!=true||cfg.enhanced?.Valid()!=true||cfg.enhanced_melee?.Valid()!=true||cfg.enhanced_ranged?.Valid()!=true||cfg.lord?.Valid(16f)!=true||
                    !(cfg.lord_body_radius>=cfg.body_radius&&cfg.lord_body_radius<=1.2f&&cfg.lord_move_speed>0f&&cfg.lord_move_speed<=8f&&cfg.lord_spawn_lead>=3.2f&&cfg.lord_spawn_lead<=15f&&
                      cfg.lord_charge_fraction>0f&&cfg.lord_charge_fraction<=1f&&cfg.lord_charge_reach>=0f&&cfg.lord_charge_reach<=4f&&
                      cfg.lord_evolved_charge_fraction>=cfg.lord_charge_fraction&&cfg.lord_evolved_charge_fraction<=1f&&
                      cfg.lord_evolved_hp_mult>=1f&&cfg.lord_evolved_hp_mult<=3f&&cfg.lord_evolved_damage_mult>=1f&&cfg.lord_evolved_damage_mult<=3f&&
                      cfg.lord_evolved_defense_base>=0f&&cfg.lord_evolved_defense_base<=.9f&&cfg.lord_evolved_defense_per_ally>=0f&&
                      cfg.lord_evolved_defense_base+5*cfg.lord_evolved_defense_per_ally<=.9f&&cfg.lord_evolved_defense_radius>0f&&cfg.lord_evolved_defense_radius<=10f&&
                      cfg.first_wave_sec>0f&&cfg.first_wave_sec<=120f&&cfg.wave_interval_sec>0f&&cfg.wave_interval_sec<=1200f&&
                      cfg.side_speed_mult>=1f&&cfg.side_speed_mult<=1.5f&&
                      cfg.march_from_sec>=0f&&cfg.march_from_sec<=1200f&&
                      cfg.march_per_min_frac>=0f&&cfg.march_per_min_frac<=.5f&&cfg.march_max_mult>=1f&&cfg.march_max_mult<=2f&&
                      cfg.mid_regular_until_sec>cfg.first_wave_sec&&cfg.mid_regular_until_sec<=1200f&&
                      cfg.lane_bonus_until_sec>0f&&cfg.lane_bonus_until_sec<=1200f&&
                      cfg.exp_boost_from_sec>=0f&&cfg.exp_boost_from_sec<cfg.exp_boost_until_sec&&
                      cfg.exp_boost_until_sec<=cfg.lane_bonus_until_sec&&
                      cfg.gold_lane_siege_mult>=1f&&cfg.gold_lane_siege_mult<=4f&&
                      cfg.exp_lane_siege_mult>=1f&&cfg.exp_lane_siege_mult<=4f&&
                      cfg.exp_boost_mult>=cfg.exp_lane_siege_mult&&cfg.exp_boost_mult<=4f&&
                      cfg.pursuit_extra>=0f&&cfg.pursuit_extra<=8f&&
                      cfg.nearby_gold_fraction>0f&&cfg.nearby_gold_fraction<=1f&&
                      cfg.nearby_gold_share_bonus>=0f&&cfg.nearby_gold_share_bonus<=1f&&
                      cfg.late_per_min_frac>=0f&&cfg.late_per_min_frac<=1f&&
                      cfg.late_max_mult>=1f&&cfg.late_max_mult<=5f)))
                    throw new ArgumentException("Invalid three-route minion rules.");
                for (int team = 0; team < 2; team++)
                    for (int route = 0; route < 3; route++)
                        for (int tier = 0; tier < 3; tier++)
                        {
                            int count = 0;
                            foreach (var b in buildings)
                                if (b.Team == team && !b.IsCore && b.Route == route && b.Tier == tier) count++;
                            if (count != 1) throw new ArgumentException("Each lane needs three ordered towers for each team.");
                        }
            }
            marchStart=FullFormation?SkillTiming.Ticks(cfg.march_from_sec):0;
            radii = new List<float>(bodyRadii).ToArray();
            nextDefense = new uint[buildings.Count];
            towerRewarded = new bool[buildings.Count];
            for (int i = 0; i < buildings.Count; i++)
                towerRewarded[i] = buildings[i].IsCore || buildings[i].Health <= 0f;
            lastHero = new int[buildings.Count];
            repeatedHits = new int[buildings.Count];
            Array.Fill(lastHero, -1);
            defenseHero=new int[buildings.Count];Array.Fill(defenseHero,-1);
            pendingRetaliation=new int[buildings.Count];Array.Fill(pendingRetaliation,-1);
            defenseCreep=new Creep?[buildings.Count];defenseImpacts=new DefenseImpact[buildings.Count];
            if(HasThreeRoutes&&(!(tower.outer_shield_sec>=0f&&tower.outer_shield_sec<=1200f)||
                !(tower.outer_shield_hp>=0f&&tower.outer_shield_hp<=10000f)||
                !(tower.shield_gold_per_damage>=0f&&tower.shield_gold_per_damage<=2f)||
                !(tower.inner_guard_before_sec>=0f&&tower.inner_guard_before_sec<=1200f&&
                  tower.inner_guard_duration_sec>=0f&&tower.inner_guard_duration_sec<=1200f&&
                  tower.inner_guard_damage_mult>=0f&&tower.inner_guard_damage_mult<=1f)||
                !(tower.base_ward_before_sec>=0f&&tower.base_ward_before_sec<=1200f&&
                  tower.base_ward_damage_fraction>=0f&&tower.base_ward_damage_fraction<=1f&&
                  tower.base_ward_knockback>=0f&&tower.base_ward_knockback<=8f&&tower.base_ward_lord_damage_fraction>=0f&&tower.base_ward_lord_damage_fraction<=1f)))
                throw new ArgumentException("Invalid outer tower shield rules.");
            Objectives = new LaneObjectives(buildings, tower.gates, tower.hero_damage_mult_without_creeps,
                tower.creep_damage_mult, core.creep_damage_mult, tower.early_guard_sec, tower.early_guard_mult,
                HasThreeRoutes?tower.outer_shield_sec:0f,HasThreeRoutes?tower.outer_shield_hp:0f,
                HasThreeRoutes?tower.inner_guard_before_sec:0f,HasThreeRoutes?tower.inner_guard_duration_sec:0f,
                tower.inner_guard_damage_mult,HasThreeRoutes?tower.base_ward_before_sec:0f,
                core.repair_delay_sec,core.repair_interval_sec,core.repair_fraction,
                core.fortify_radius>0f?core.hero_damage_mult_without_creeps:tower.hero_damage_mult_without_creeps);
        }

        internal int BlessingRouteCount => Math.Max(1, laneOffsets.Length);

        internal int ChooseBlessingRoute(int team, OfflineSkirmish match, bool bot)
        {
            var best = (NoTowers: true, Seen: int.MaxValue, NegativeTowers: 0);
            var choice = 0;
            for (int route = 0; route < BlessingRouteCount; route++)
            {
                var towers = 0;
                var seen = 0;
                for (int i = 0; i < Objectives.BuildingCount; i++)
                {
                    var b = Objectives.BuildingAt(i);
                    if (b.Team == team || b.IsCore || b.Health <= 0f) continue;
                    if (HasThreeRoutes) { if (b.Route == route) towers++; continue; }
                    var nearest = 0;
                    for (int j = 1; j < laneOffsets.Length; j++)
                        if (Math.Abs(b.Position.X - laneOffsets[j]) < Math.Abs(b.Position.X - laneOffsets[nearest])) nearest = j;
                    if (nearest == route) towers++;
                }
                if (bot && match.Guardian != null && laneOffsets.Length > 0)
                    for (int j = 0; j < match.PlayerCount; j++)
                    {
                        var p = match.PlayerAt(j);
                        if (p.Alive && p.Hero.Spec.Team != team && match.CanSeeHero(team, j) &&
                            (HasThreeRoutes ? routes[route].DistanceTo(p.Hero.Position) : Math.Abs(p.Hero.Position.X - laneOffsets[route])) <= match.Guardian.Balance.blessing_bot_lane_radius) seen++;
                    }
                var candidate = (NoTowers: towers == 0, Seen: seen, NegativeTowers: -towers);
                if (candidate.CompareTo(best) < 0) { best = candidate; choice = route; }
            }
            return choice;
        }

        // The Lord exploits the fewest remaining towers, then the least HP.
        // A healing escort reinforces the march against the most total HP.
        // Stable route order breaks equal scores deterministically.
        internal int ChooseLordRoute(int team)=>ChooseSiegeRoute(team,false);
        internal int ChooseEscortRoute(int team)=>ChooseSiegeRoute(team,true);
        private int ChooseSiegeRoute(int team,bool escort)
        {
            int bestRoute=0,bestCount=int.MaxValue;
            float bestHp=escort?float.NegativeInfinity:float.PositiveInfinity;
            for(int route=0;route<BlessingRouteCount;route++)
            {
                int count=0;float hp=0f;
                for(int i=0;i<Objectives.BuildingCount;i++)
                {
                    var b=Objectives.BuildingAt(i);
                    if(b.Team==team||b.IsCore||b.Health<=0f||b.Route!=route)continue;
                    count++;hp+=b.Health;
                }
                if(escort?hp>bestHp:count<bestCount||(count==bestCount&&hp<bestHp))
                {bestRoute=route;bestCount=count;bestHp=hp;}
            }
            return bestRoute;
        }

        public int? WinnerAtTimeLimit()
        {
            if (Objectives.Winner.HasValue) return Objectives.Winner;
            // Preserve a one-ULP difference in core health. Two distinct
            // float values may round to the same float percentage.
            double left = 0d, right = 0d;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var b = Objectives.BuildingAt(i);
                if (!b.IsCore) continue;
                if (b.Team == 0) left = (double)b.Health / b.MaxHealth;
                else right = (double)b.Health / b.MaxHealth;
            }
            return left > right ? 0 : right > left ? 1 : (int?)null;
        }

        // Optional offline diagnostics, invoked after damage caps and shield settlement.
        internal readonly struct StructureHit
        {
            public readonly int Index, HeroIndex, CreepId;
            public readonly uint Tick;
            public readonly float Hp, Shield;
            public readonly long ShieldGoldMilli;
            public readonly bool Lord;
            internal StructureHit(int index, uint tick, int heroIndex, Creep? creep,
                float applied, float shield, long shieldGoldMilli)
            {
                Index=index; Tick=tick; HeroIndex=heroIndex;
                CreepId=creep?.Id ?? 0; Lord=creep?.IsLord ?? false;
                Hp=applied-shield; Shield=shield; ShieldGoldMilli=shieldGoldMilli;
            }
        }
        internal event Action<StructureHit>? StructureDamaged;

        internal float KitCreepRadius => cfg.body_radius;
        internal float KitBuildingRadius(int index) => radii[index];

        internal bool KitHitBuilding(int index, int team, float damage, uint tick,int attacker=-1,OfflineSkirmish? match=null)
        {
            var target = Objectives.BuildingAt(index);
            float reach=target.IsCore&&core.fortify_radius>0f?core.fortify_radius:tower.fortify_radius;
            bool waveNearby=HasCover(team,target,reach);
            if(match!=null&&attacker>=0)damage*=match.StructurePower(attacker,!target.IsCore&&target.Tier==0&&!target.Inner);
            if(!target.IsCore&&match!=null)damage*=match.FieldTowerFactor;
            float actual=Objectives.Hit(index,team,damage,false,waveNearby,tick,out float shieldDamage);
            if(actual>0f&&attacker>=0&&match!=null){match.Neutrals?.MarkCombat(attacker,tick);match.AuditBuildingDamage(attacker,actual);}
            long goldMilli=0;
            if(shieldDamage>0f&&attacker>=0&&match!=null&&match.PlayerAt(attacker).Hero.Spec.Team==team)
                goldMilli=match.Economy?.GrantMapGold(attacker,shieldDamage*tower.shield_gold_per_damage) ?? 0;
            if(actual>0f)
                StructureDamaged?.Invoke(new StructureHit(index,tick,attacker,null,actual,shieldDamage,goldMilli));
            return actual>0f;
        }

        internal bool TryHeroAttack(MatchMotion.HeroState hero, float range, float damage, uint tick, int finisherIndex = -1, OfflineSkirmish? match = null)
        {
            int creep = NearestCreep(hero.Spec.Team, hero.Position, range, match: match);
            if (creep >= 0)
            {
                match?.FaceContact(finisherIndex,creeps[creep].Position);
                DamageCreep(creeps[creep],damage,finisherIndex,match);
                return true;
            }
            int building = NearestBuilding(hero.Spec.Team, hero.Position, range);
            if (building < 0) return false;
            if(!KitHitBuilding(building,hero.Spec.Team,damage,tick,finisherIndex,match))return false;
            match?.FaceContact(finisherIndex,Objectives.BuildingAt(building).Position);
            return true;
        }

        // A preview can only count escorts known to the viewer. During impact
        // every live escort contributes, including those concealed by fog.
        internal float ExpectedCreepDamage(Creep target,float damage,OfflineSkirmish? match,int observerTeam=-1)
        {
            if(target.LordEvolved&&match!=null)
            {
                int nearby=0;
                for(int hero=0;hero<match.PlayerCount;hero++)
                {
                    var p=match.PlayerAt(hero);
                    if(p.Alive&&p.Hero.Spec.Team==target.Team&&
                        (observerTeam<0||match.CanSeeHero(observerTeam,hero))&&
                        Vector2.DistanceSquared(p.Hero.Position,target.Position)<=
                        cfg.lord_evolved_defense_radius*cfg.lord_evolved_defense_radius)nearby++;
                }
                damage*=1f-Math.Min(.9f,cfg.lord_evolved_defense_base+nearby*cfg.lord_evolved_defense_per_ally);
            }
            return damage;
        }

        internal void DamageCreep(Creep target,float damage,int finisherIndex=-1,OfflineSkirmish? match=null)
        {
            if(Objectives.Winner.HasValue||match?.FinalResult!=null)return;
            if (target.Health <= 0f || !(damage > 0f) || float.IsInfinity(damage)) return;
            if(finisherIndex>=0&&match!=null)match.Neutrals?.MarkCombat(finisherIndex,match.TickIndex);
            damage=ExpectedCreepDamage(target,damage,match);
            float priorHealth=target.Health;
            target.Health = Math.Max(0f, target.Health - damage);
            match?.AuditMinionDamage(finisherIndex,priorHealth-target.Health);
            if (target.Health <= 0f)
            {
                target.LastHitHero=finisherIndex;
                if(deathPresentation!=null && creepDeathCues!=null && (target.Team==deathTeam || !deathPresentation.UsesTeamVision ||
                    deathPresentation.CanSeePoint(deathTeam,target.Position,target.BodyRadius)))
                {
                    if(creepDeathCues.Count>=256)creepDeathCues.RemoveAt(0);
                    creepDeathCues.Add((target.Id,target.Team,deathPresentation.TickIndex,target.Position,target.BodyRadius));
                    if(target.ReviewWave>0)deathPresentation.ObserveMissedCreep(target,WaveSize(target.Route,target.ReviewWave));
                }
            }
        }

        internal void HitCreepsWithDash(int team, Vector2 position, float radius, float damage, uint stunnedUntil,int finisherIndex=-1,OfflineSkirmish? match=null)
        {
            foreach (var target in creeps)
            {
                if (target.Health <= 0f || target.Team == team || Edge(position,target.Position,target.BodyRadius)>radius)
                    continue;
                DamageCreep(target,damage,finisherIndex,match);
                if (target.Health > 0f) target.StunnedUntil = Math.Max(target.StunnedUntil, stunnedUntil);
            }
        }

        internal float AssignedRoute(float slot) => routes[slot < 0f ? 0 : slot > 0f ? 2 : 1].lane;
        internal float PositionRoleRoute(ArenaRole role) => routes[ArenaRoles.Route(role)].lane;
        public bool InEnemyJungle(int team,Vector2 point,float extent,float centerMargin,float laneMargin)
        {
            if(!HasThreeRoutes||(uint)team>=2||Math.Abs(point.X)>extent||Math.Abs(point.Y)>extent)return false;
            Vector2 own=Vector2.Zero,other=Vector2.Zero;
            for(int i=0;i<Objectives.BuildingCount;i++)
            {
                var b=Objectives.BuildingAt(i);
                if(!b.IsCore)continue;
                if(b.Team==team)own=b.Position;else other=b.Position;
            }
            Vector2 axis=other-own;
            if(axis.LengthSquared()<.001f)return false;
            // Territory is the opposite diagonal half, excluding the neutral
            // central border and all navigable lane corridors.
            if(Vector2.Dot(point-(own+other)*.5f,Vector2.Normalize(axis))<=centerMargin)return false;
            foreach(var route in routes)
                if(route.DistanceTo(point)<=route.width*.5f+laneMargin)return false;
            return true;
        }
        internal Vector2 Approach(MatchMotion.HeroState hero) =>
            HasThreeRoutes ? routes[ArenaRoute.FromLane(routes, AssignedRoute(hero.Spec.Slot))].Forward(hero.Spec.Team, hero.Position)-hero.Position :
            Goal(hero.Spec.Team, hero.Position, Math.Sign(hero.Position.X)) - hero.Position;
        // A solo laner can set a maximum lead over its own front creep.
        // Compare distances along the route, including the side-lane bends.
        internal bool AheadOfWave(int team, int route, Vector2 from, float lead)
        {
            var path = routes[route];
            float here = path.TeamProgress(team, from);
            if (here >= path.Length * .5f) return false;
            float front = float.NegativeInfinity;
            foreach (var c in creeps)
                if (c.Team == team && c.Route == route && !c.IsSummon && c.Health > 0f &&
                    Vector2.DistanceSquared(c.Position, from) <= path.width * path.width)
                    front = Math.Max(front, path.TeamProgress(team, c.Position));
            // Release near the clash or immediately if the wave is lost.
            return front > float.NegativeInfinity && here > front + lead &&
                front < path.Length * .5f - path.width * .5f;
        }

        internal Vector2 RouteApproach(int team, Vector2 from, float lane, bool opening)
        {
            var route = routes[ArenaRoute.FromLane(routes, lane)];
            return route.Forward(team, from, opening ? .32f : 1f) - from;
        }

        internal bool BotWaitForFirstWave(int team, float lane, float stagingDepth, uint tick)
        {
            // Never stall if the first wave is intercepted or the map has no waves.
            if (!cfg.enabled || cfg.per_wave <= 0 || cfg.wave_interval_sec <= 0f ||
                tick >= SkillTiming.Ticks(FirstWaveSeconds+cfg.wave_interval_sec)) return false;
            int route = -1;
            for (int i = 0; i < laneOffsets.Length; i++)
                if (Math.Abs(laneOffsets[i] - lane) < .01f) { route = i; break; }
            if (route < 0) return false;
            float side = team == 0 ? -1f : 1f;
            foreach (var creep in creeps)
                if (!creep.IsSummon&&creep.Team==team&&creep.Health>0f&&creep.Route==route&&
                    (HasThreeRoutes ? routes[route].TeamProgress(team, creep.Position) >= routes[route].Length*.32f : side * creep.Position.Y <= stagingDepth)) return false;
            return true;
        }

        internal bool TryBotSiegeGoal(int team, Vector2 from, float lane, float offLanePenalty,
            out Vector2 goal, out float radius)
        {
            goal = from;
            radius = 0f;
            float best = float.PositiveInfinity;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var b = Objectives.BuildingAt(i);
                if (b.Team == team || b.Health <= 0f || Objectives.IsProtected(i)) continue;
                if (HasThreeRoutes && !b.IsCore && b.Route != ArenaRoute.FromLane(routes, lane)) continue;
                float weight = !HasThreeRoutes && !b.IsCore && Math.Sign(b.Position.X) != Math.Sign(lane) ? offLanePenalty : 0f;
                float score = Vector2.Distance(from, b.Position) + weight;
                if (score >= best) continue;
                best = score;
                goal = b.Position;
                radius = radii[i];
            }
            return !float.IsInfinity(best);
        }

        internal bool TryBotWaveSiege(int team, Vector2 from, float lane, float towerReach, float laneJoin, out int index)
        {
            index = -1;
            float max = towerReach + laneJoin;
            float best = max * max;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var towerTarget = Objectives.BuildingAt(i);
                if (towerTarget.Team == team || towerTarget.IsCore || towerTarget.Health <= 0f ||
                    (HasThreeRoutes ? towerTarget.Route != ArenaRoute.FromLane(routes, lane) : Math.Sign(towerTarget.Position.X) != Math.Sign(lane)) || Objectives.IsProtected(i)) continue;
                float d = Vector2.DistanceSquared(towerTarget.Position, from);
                if (d >= best || !HasCover(team,towerTarget,towerReach)) continue;
                index = i;
                best = d;
            }
            return index >= 0;
        }

        internal bool TryBotWaveHit(MatchMotion.HeroState actor, int index, float range, float damage, uint tick, float towerReach,int attacker=-1,OfflineSkirmish? match=null)
        {
            var b = Objectives.BuildingAt(index);
            if (b.IsCore || b.Team == actor.Spec.Team || b.Health <= 0f ||
                Edge(actor.Position, b.Position, radii[index]) > range || !HasCover(actor.Spec.Team,b,towerReach))
                return false;
            if(!KitHitBuilding(index, actor.Spec.Team, damage, tick,attacker,match))return false;
            match?.FaceContact(attacker,b.Position);
            return true;
        }

        // Returns the nearest visible attacker rather than the tower centre,
        // which is a solid obstacle. Never expose a hidden unit to the bot.
        internal bool TryVisiblePush(OfflineSkirmish match,int team,LaneObjectives.Building towerAt,out Vector2 point)
        {
            point=default;
            if(towerAt.Team!=team || towerAt.Health<=0f || towerAt.IsCore)return false;
            bool found=false;
            float reach=Math.Max(TowerReach,tower.vision_range);
            float best=reach*reach;
            for(int j=0;j<match.PlayerCount;j++)
            {
                var p=match.PlayerAt(j);
                if(!p.Alive || p.Hero.Spec.Team==team)continue;
                float d=Vector2.DistanceSquared(p.Hero.Position,towerAt.Position);
                if(d>best || !match.CanSeeHero(team,j))continue;
                best=d;point=p.Hero.Position;found=true;
            }
            for(int j=0;j<creeps.Count;j++)
            {
                var c=creeps[j];
                if(c.Health<=0f || c.Team==team || c.Route!=towerAt.Route || c.IsSummon)continue;
                float d=Vector2.DistanceSquared(c.Position,towerAt.Position);
                if(d>best || !match.CanSeePoint(team,c.Position,c.BodyRadius))continue;
                best=d;point=c.Position;found=true;
            }
            return found;
        }

        internal bool BotNearThreatenedTower(int team, Vector2 from, Vector2 threat, float defend, float reach)
        {
            float enemyLimit = reach + 2f;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var t = Objectives.BuildingAt(i);
                if (t.Team == team && !t.IsCore && t.Health > 0f &&
                    Vector2.DistanceSquared(from, t.Position) <= defend * defend &&
                    Vector2.DistanceSquared(threat, t.Position) <= enemyLimit * enemyLimit) return true;
            }
            return false;
        }

        internal float PredictedTowerDps(Creep c) => cfg.attack_damage * c.DamageMultiplier *
            c.TowerDamageMultiplier * tower.creep_damage_mult / Math.Max(.05f,c.AttackCooldown);

        internal bool BotHasTowerCover(int team, Vector2 at, float reach)
        {
            for(int i=0;i<Objectives.BuildingCount;i++)
            {
                var target=Objectives.BuildingAt(i);
                if(target.Position==at&&target.Team!=team&&target.Health>0f)
                    return HasCover(team,target,reach);
            }
            return false;
        }

        // A minion pushed across a lane boundary never opens a different
        // tower. Any lane can escort the final push against an exposed core.
        private bool HasCover(int team,LaneObjectives.Building target,float reach)
        {
            float radius=target.IsCore&&core.fortify_radius>0f?core.fortify_radius:tower.fortify_radius;
            // The structure defines protection. An attacker's awareness or
            // attack range must not shorten the same wave's cover for bots.
            if(radius>0f)reach=radius;
            float limit=reach*reach;
            foreach(var c in creeps)
                if(!c.IsSummon&&c.Team==team&&c.Health>0f&&
                    (target.IsCore||target.Route<0||c.Route==target.Route)&&
                    Vector2.DistanceSquared(c.Position,target.Position)<=limit)return true;
            return false;
        }

        // Fixed map structures have a public health meter, shared by
        // the minimap and tactical bots. It never discloses a hero or
        // neutral monster position/health or any attacker's identity.
        public float PublicStructureHealthFraction(int index)
        {
            var structure=Objectives.BuildingAt(index);
            return structure.MaxHealth>0f?Math.Clamp(structure.Health/structure.MaxHealth,0f,1f):0f;
        }

        internal bool BotUnderUncoveredTower(int team, Vector2 position, float reach, float lowHealth)
        {
            float limit = reach + .5f;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var t = Objectives.BuildingAt(i);
                if (t.Team == team || t.IsCore || t.Health <= 0f ||
                    Vector2.DistanceSquared(position, t.Position) > limit * limit ||
                    PublicStructureHealthFraction(i)<lowHealth) continue;
                if (!HasCover(team,t,reach)) return true;
            }
            return false;
        }

        internal Vector2 BotRespectTowers(int team, Vector2 from, Vector2 move, float reach, float lowHealth, float body=0f)
        {
            var step = move.LengthSquared() >= .000001f ? Vector2.Normalize(move) * .6f : Vector2.Zero;
            float edge=HasThreeRoutes?tower.attack_range+body:reach;
            float check = edge + .6f, escape = edge + .3f;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var t = Objectives.BuildingAt(i);
                if (t.Team == team || t.IsCore || t.Health <= 0f ||
                    Vector2.DistanceSquared(from + step, t.Position) > check * check ||
                    PublicStructureHealthFraction(i)<lowHealth ||
                    HasCover(team,t,reach)) continue;
                var away = from - t.Position;
                if(HasThreeRoutes&&Vector2.Dot(move,away)>0f)continue;
                return away.LengthSquared() < escape * escape ? away : Vector2.Zero;
            }
            return move;
        }

        // A single real defensive pulse, armed by premature loss of the
        // preceding tower. It cannot be triggered twice or by an allied wave.
        private void TryBaseWard(int index,OfflineSkirmish sim,MatchMotion motion,uint tick)
        {
            if(!Objectives.BaseWardPending(index))return;
            var b=Objectives.BuildingAt(index);
            float reach=tower.attack_range;
            bool normalWave=false;
            foreach(var c in creeps)
                if(!c.IsSummon&&c.Team!=b.Team&&c.Route==b.Route&&c.Health>0f&&
                    Edge(b.Position,c.Position,c.BodyRadius)<=reach&&(!sim.UsesTeamVision||sim.CanSeePoint(b.Team,c.Position,c.BodyRadius)))
                {normalWave=true;break;}
            if(!WardFires(sim,index,normalWave,tick))return;
            if(!Objectives.TriggerBaseWard(index,tick))return;
            Vector2 Away(Vector2 position)
            {
                var delta=position-b.Position;
                return delta.LengthSquared()>.000001f?Vector2.Normalize(delta):
                    (b.Team==0?Vector2.UnitY:-Vector2.UnitY);
            }
            foreach(var c in creeps)
                if(c.Health>0f&&c.Team!=b.Team&&c.Route==b.Route&&Edge(b.Position,c.Position,c.BodyRadius)<=reach)
                {
                    DamageCreep(c,c.MaxHealth*(c.IsLord?tower.base_ward_lord_damage_fraction:tower.base_ward_damage_fraction));
                    if(c.Health>0f&&!c.IsLord)c.Position=motion.MoveOtherBody(c.Position,Away(c.Position)*tower.base_ward_knockback,c.BodyRadius);
                }
            sim.CaptureBrushTransitions();
            for(int j=0;j<sim.PlayerCount;j++)
            {
                var h=sim.PlayerAt(j);
                if(h.Alive&&h.Hero.Spec.Team!=b.Team&&Edge(b.Position,h.Hero.Position,h.Hero.Spec.BodyRadius)<=reach)
                    motion.DashHero(j,Away(h.Hero.Position),tower.base_ward_knockback);
            }
            sim.ApplyBrushTransitions();
        }

        internal void PracticeMinion(int team,Vector2 point,uint until)
        {
            var spawn=new LaneObjectives.WaveSpawn(team,routes[1].lane,point,cfg.hp_max,1f,1);
            creeps.Add(new Creep(++lastId,spawn,cfg,CreepKind.Melee,RulesFor(CreepKind.Melee),0,0){StunnedUntil=until});
        }

        internal bool TrySummon(OfflineSkirmish sim,MatchMotion motion,int owner,OfflineSkirmish.KitSkill skill)
        {
            if(!HasThreeRoutes||sim.Ended||skill.map_summon_sec<=0f||!sim.PlayerAt(owner).Alive)return false;
            foreach(var c in creeps)if(c.IsSummon&&c.SummonOwner==owner&&c.Health>0f)return false;
            var h=sim.PlayerAt(owner).Hero;Vector2? place=null;
            float body=skill.map_summon_body;
            // Do not spawn on a hero, existing wave, or physical barrier.
            for(int j=0;j<8&&!place.HasValue;j++)
            {
                float angle=h.Facing+j*MathF.PI/4f;
                var point=h.Position+new Vector2(MathF.Cos(angle),MathF.Sin(angle))*(h.Spec.BodyRadius+body+.55f);
                if(!motion.IsBodyLegal(point,body))continue;
                bool occupied=false;
                foreach(var c in creeps)
                    if(c.Health>0f&&MatchMotion.OverlapsBody(c.Position,c.BodyRadius,point,body)){occupied=true;break;}
                for(int i=0;i<sim.PlayerCount&&!occupied;i++)
                {
                    var p=sim.PlayerAt(i);
                    if(p.Alive&&MatchMotion.OverlapsBody(p.Hero.Position,p.Hero.Spec.BodyRadius,point,body))occupied=true;
                }
                if(!occupied)place=point;
            }
            if(!place.HasValue)return false;
            int route=ArenaRoute.Nearest(routes,place.Value);
            creeps.Add(new Creep(++lastId,owner,h.Spec.Team,route,routes[route].lane,place.Value,
                sim.TickIndex+Math.Max(1u,SkillTiming.Ticks(skill.map_summon_sec)),skill));
            activeSummons++;return true;
        }

        // Expiry is removed before movement or vision; a summon does not
        // yield lane income on expiry, owner death or enemy kill.
        internal void ExpireSummons(OfflineSkirmish sim,uint now)
        {
            if(activeSummons==0)return;
            for(int i=creeps.Count-1;i>=0;i--)
            {
                var c=creeps[i];
                if(!c.IsSummon||(c.SummonExpiresAt>now&&sim.PlayerAt(c.SummonOwner).Alive))continue;
                creeps.RemoveAt(i);activeSummons--;
            }
        }
        internal void ClearSummons(){if(activeSummons>0)creeps.RemoveAll(c=>c.IsSummon);activeSummons=0;}

        private void TickSummon(Creep c,OfflineSkirmish sim,MatchMotion motion,uint tick)
        {
            var owner=sim.PlayerAt(c.SummonOwner);
            if(!owner.Alive||tick>=c.SummonExpiresAt)return;
            var anchor=owner.Hero.Position;float leash=c.SummonLeash;
            int hero=-1,creep=-1;
            if(!sim.ScoutReturning(c.SummonOwner)&&Vector2.DistanceSquared(c.Position,anchor)<=leash*leash)
            {
                // All targeting uses the same canonical team view; no hidden
                // hero or neutral coordinate is consulted for its decisions.
                float range=Math.Max(c.AttackRange,Math.Min(6f,leash));
                hero=NearestHero(sim,c.Team,c.Position,range);
                if(hero>=0&&Vector2.DistanceSquared(sim.PlayerAt(hero).Hero.Position,anchor)>leash*leash)hero=-1;
                creep=NearestCreep(c.Team,c.Position,range,match:sim);
                if(creep>=0&&Vector2.DistanceSquared(creeps[creep].Position,anchor)>leash*leash)creep=-1;
            }
            var goal=anchor;
            float dist=float.PositiveInfinity;
            if(creep>=0){goal=creeps[creep].Position;dist=Edge(c.Position,goal,creeps[creep].BodyRadius);}
            if(hero>=0)
            {
                var h=sim.PlayerAt(hero).Hero;float d=Edge(c.Position,h.Position,h.Spec.BodyRadius);
                if(d<=dist){goal=h.Position;dist=d;creep=-1;}else hero=-1;
            }
            if(dist<=c.AttackRange)
            {
                if(tick<c.NextAttack)return;
                float damage=c.SummonDamage*sim.SkillDamagePower(c.SummonOwner);
                if(hero>=0)sim.ApplySummonDamage(hero,damage,c.Team,c.SummonOwner);
                else if(creep>=0)DamageCreep(creeps[creep],damage,c.SummonOwner,sim);
                var dir=goal-c.Position;if(dir.LengthSquared()>.000001f)c.Facing=Vector2.Normalize(dir);
                c.AttackTick=tick;c.AttackPoint=goal;c.AttackHero=hero;c.NextAttack=tick+Delay(c.AttackCooldown);
                return;
            }
            Vector2 delta=goal-c.Position;
            if(delta.LengthSquared()<1.2f*1.2f&&hero<0&&creep<0)return;
            float step=c.MoveSpeed/MatchMotion.TickRate;
            if(delta.LengthSquared()>.000001f)
            {
                var prior=c.Position;
                c.Position=motion.MoveSummonedBody(c.Position,delta,step,c.BodyRadius,c.SummonDetour!,hero>=0||creep>=0?1:0);
                if(Vector2.DistanceSquared(prior,c.Position)>.000001f)c.Facing=Vector2.Normalize(c.Position-prior);
            }
        }

        internal void Tick(OfflineSkirmish sim, MatchMotion motion)
        {
            uint tick = sim.TickIndex;
            if (sim.Expedition==null && cfg.enabled && LaneObjectives.IsWaveTick(tick,FirstWaveSeconds,cfg.wave_interval_sec))
            {
                if(HasThreeRoutes)
                {
                    float power=LaneObjectives.WavePower(tick,cfg.late_start_sec,cfg.late_per_min_frac,cfg.late_max_mult);
                    wave.Clear();
                    // Build the formation directly on the route in stable
                    // team/route/slot order. Mid has one extra early archer.
                    for(int team=0;team<2;team++)
                    for(int route=0;route<routes.Length;route++)
                    {
                        var r=routes[route];
                        int count=WaveSize(route,tick);
                        for(int slot=0;slot<count;slot++)
                        {
                            float lead=SlotLead(count,slot);
                            wave.Add(new LaneObjectives.WaveSpawn(team,r.lane,r.TeamAt(team,lead),
                                cfg.hp_max*power,power,route,slot));
                        }
                    }
                }
                else LaneObjectives.FillWave(wave,laneOffsets,cfg.per_wave,cfg.wave_gap_x,cfg.spawn_offset,
                    cfg.lane_spawn_frac,coreZ,motion.HalfExtent,motion.Margin,cfg.hp_max,tick,
                    cfg.late_start_sec,cfg.late_per_min_frac,cfg.late_max_mult);
                int route0 = -1, route1 = -1;
                bool banner0=false,banner1=false,lord0=false,lord1=false;
                var guardian=sim.Guardian;
                if(wave.Count>0&&guardian!=null)
                {
                    if(!guardian.ConsumeWave(0,out route0,out banner0,out lord0))route0=-1;
                    if(!guardian.ConsumeWave(1,out route1,out banner1,out lord1))route1=-1;
                }
                bool lordMode=guardian?.LordMode==true;
                foreach (var spawn in wave)
                {
                    int rewardRoute=spawn.Team==0?route0:route1;
                    bool empowered=lordMode?rewardRoute>=0||guardian!.SplitBonus(spawn.Team,spawn.Route,tick):spawn.Route==rewardRoute;
                    bool banner=empowered&&(spawn.Team==0?banner0:banner1)&&spawn.Slot==WaveSize(spawn.Route,tick)-1;
                    float mult=empowered&&guardian!=null?(lordMode?guardian.Balance.lord_minion_hp_mult:
                        guardian.Balance.blessing_creep_hp_mult*(banner?guardian.Balance.blessing_banner_hp_mult:1f)):1f;
                    var kind=SpawnKind(spawn.Team,spawn.Route,spawn.Slot,tick);
                    var reward=LaneReward(spawn.Route,kind,tick);
                    creeps.Add(new Creep(++lastId,spawn,cfg,kind,RulesFor(kind),reward.Gold,reward.Xp,mult,empowered,banner));
                    creeps[creeps.Count-1].ReviewWave=tick;
                }
                if(FullFormation&&guardian is {LordMode:true})
                {
                    void SpawnLord(int team,int route)
                    {
                        if(route<0||route>=routes.Length)return;
                        var r=routes[route];
                        Vector2 pos=motion.MoveOtherBody(r.TeamAt(team,cfg.lord_spawn_lead),Vector2.Zero,cfg.lord_body_radius);
                        float scale=wave.Count>0?wave[0].DamageMultiplier:1f;
                        var spawn=new LaneObjectives.WaveSpawn(team,r.lane,pos,cfg.hp_max*scale,scale,route,0);
                        creeps.Add(new Creep(++lastId,spawn,cfg,CreepKind.Lord,RulesFor(CreepKind.Lord),1f,1f,
                            lordEvolved:guardian.LordEvolvedAt(tick)));
                        if(guardian.SuppressCharge(team,tick))creeps[creeps.Count-1].LordChargeUsed=true;
                    }
                    if(lord0)SpawnLord(0,route0);
                    if(lord1)SpawnLord(1,route1);
                }
            }

            UpdateHolds(sim,tick);
            TickField(sim,motion,tick);
            activeBanners.Clear();
            if (sim.Guardian != null)
                foreach (var c in creeps)
                    if (c.Banner && c.Health > 0) activeBanners.Add(c);
            for(int pass=0;pass<(sim.AlternateMapCreepOrder?2:1);pass++)
            foreach(var c in creeps)
            {
                if(sim.AlternateMapCreepOrder&&c.Team!=((sim.RedFirst?1:0)^pass))continue;
                if(c.Health<=0f||tick<c.StunnedUntil||Objectives.Winner.HasValue||Waiting(c,tick))continue;
                if(c.IsSummon){TickSummon(c,sim,motion,tick);continue;}
                if(c.Kind is CreepKind.Escort or CreepKind.Companion){TickEscort(c,sim,motion,tick);continue;}
                if(!c.IsLord)c.MoveSpeed=MarchSpeed(c.Route,tick);
                int ci=NearestCreep(c.Team,c.Position,cfg.aggro_range,HasThreeRoutes?c.Route:-1,sim);
                int hi = NearestHero(sim,c.Team,c.Position,cfg.aggro_range,HasThreeRoutes?0f:c.Lane,
                    FullFormation?c.Route:-1);
                int bi = NearestBuilding(c.Team,c.Position,cfg.aggro_range,HasThreeRoutes?0f:c.Lane,route:HasThreeRoutes?c.Route:-1);
                bool charge=c.IsLord&&!c.LordChargeUsed&&bi>=0&&!Objectives.BuildingAt(bi).IsCore&&
                    Edge(c.Position,Objectives.BuildingAt(bi).Position,radii[bi])<=c.AttackRange+cfg.lord_charge_reach;
                if(charge){ci=-1;hi=-1;}
                float best = float.PositiveInfinity;
                var dest = HasThreeRoutes ? routes[c.Route].Forward(c.Team, c.Position) : Goal(c.Team, c.Position, c.Lane);
                if (ci >= 0)
                {
                    dest = creeps[ci].Position;
                    best=Edge(c.Position,dest,creeps[ci].BodyRadius);
                }
                if (hi >= 0)
                {
                    var h = sim.PlayerAt(hi).Hero;
                    float dist = Edge(c.Position, h.Position, h.Spec.BodyRadius);
                    if (dist < best) { dest = h.Position; best = dist; ci = -1; }
                    else hi = -1;
                }
                if (bi >= 0)
                {
                    var b = Objectives.BuildingAt(bi);
                    float dist = Edge(c.Position, b.Position, radii[bi]);
                    if (dist < best) { dest = b.Position; best = dist; ci = hi = -1; }
                    else bi = -1;
                }

                if(best<=c.AttackRange||(charge&&bi>=0))
                {
                    if (tick < c.NextAttack) continue;
                    var blessing = sim.Guardian?.Balance;
                    float amount = cfg.attack_damage * c.DamageMultiplier;
                    if (c.Empowered && blessing != null)
                    {
                        amount*=sim.Guardian!.LordMode?blessing.lord_minion_damage_mult:blessing.blessing_creep_damage_mult;
                        if(bi>=0&&!Objectives.BuildingAt(bi).IsCore)
                            amount*=sim.Guardian.LordMode?blessing.lord_minion_tower_mult:blessing.blessing_tower_damage_mult;
                    }
                    if(ci>=0)DamageCreep(creeps[ci],amount,match:sim);
                    else if (hi >= 0) sim.ApplyLaneDamage(hi, amount, c.Team);
                    else if(bi>=0)
                    {
                        var target=Objectives.BuildingAt(bi);
                        float actual,shieldDamage;
                        if(!target.IsCore&&!charge)amount*=sim.FieldTowerFactor;
                        if(charge&&!target.IsCore)
                        {
                            var chargeDelta=dest-c.Position;
                            if(chargeDelta.LengthSquared()>.0001f)
                                c.Position=motion.MoveOtherBody(c.Position,Vector2.Normalize(chargeDelta)*Math.Min(cfg.lord_charge_reach,chargeDelta.Length()),c.BodyRadius);
                            float fraction=c.LordEvolved?cfg.lord_evolved_charge_fraction:cfg.lord_charge_fraction;
                            actual=Objectives.Hit(bi,c.Team,target.MaxHealth*fraction,true,true,tick,out shieldDamage,true);
                            if(actual>0f){c.LordChargeUsed=true;c.LordChargeTick=tick;}
                        }
                        else actual=Objectives.Hit(bi,c.Team,amount*(target.IsCore&&!c.IsLord?1f:c.TowerDamageMultiplier),
                            true,true,tick,out shieldDamage);
                        if(actual>0f)
                            StructureDamaged?.Invoke(new StructureHit(bi,tick,-1,c,actual,shieldDamage,0));
                    }
                    var aim = dest - c.Position;
                    if (aim.LengthSquared() > 0.000001f) c.Facing = Vector2.Normalize(aim);
                    c.AttackTick=tick;c.AttackPoint=dest;c.AttackHero=hi;
                    float speed = 1f;
                    if (blessing != null && blessing.blessing_banner_speed_mult > 1f)
                        foreach (var banner in activeBanners)
                            if (banner.Health > 0f && banner.Team == c.Team && banner.Id != c.Id &&
                                Vector2.DistanceSquared(banner.Position, c.Position) <= blessing.blessing_banner_radius * blessing.blessing_banner_radius)
                            { speed = blessing.blessing_banner_speed_mult; break; }
                    c.NextAttack = tick + Delay(c.AttackCooldown / speed);
                    continue;
                }
                var delta = dest - c.Position;
                float distance = delta.Length();
                float step=c.MoveSpeed/MatchMotion.TickRate;
                if (distance > 0f)
                {
                    var next = motion.MoveOtherBody(c.Position, delta*(Math.Min(step,distance)/distance),c.BodyRadius);
                    Vector2 traveled = next - c.Position;
                    if (traveled.LengthSquared() > 0.000001f) c.Facing = Vector2.Normalize(traveled);
                    c.Position = next;
                }
            }

            for (int i = 0; i < Objectives.BuildingCount && !Objectives.Winner.HasValue; i++)
            {
                var b = Objectives.BuildingAt(i);
                if(b.Health<=0){defenseHero[i]=-1;defenseCreep[i]=null;pendingRetaliation[i]=-1;continue;}
                if(b.IsCore)Objectives.RepairCore(i,tick);
                else TryBaseWard(i,sim,motion,tick);
                var d = b.IsCore ? core : tower;
                if(d.attack_range<=0f||d.attack_damage<=0f)continue;
                if(!ValidDefenseHero(sim,b.Team,b.Position,d.attack_range,defenseHero[i]))
                {
                    if(defenseHero[i]>=0){lastHero[i]=-1;repeatedHits[i]=0;}
                    defenseHero[i]=-1;
                }
                if(!ValidDefenseCreep(sim,b.Team,b.Position,d.attack_range,defenseCreep[i]))
                    defenseCreep[i]=null;
                int retaliation=pendingRetaliation[i];pendingRetaliation[i]=-1;
                if(defenseHero[i]<0&&ValidDefenseHero(sim,b.Team,b.Position,d.attack_range,retaliation))
                {
                    defenseHero[i]=retaliation;defenseCreep[i]=null;
                    lastHero[i]=-1;repeatedHits[i]=0;
                }
                if(tick<nextDefense[i])continue;
                int hi=defenseHero[i];
                var creepTarget=defenseCreep[i];
                if(hi<0&&creepTarget==null)
                {
                    int ci=NearestCreep(b.Team,b.Position,d.attack_range,match:sim);
                    if(ci>=0)creepTarget=defenseCreep[i]=creeps[ci];
                    else hi=defenseHero[i]=NearestHero(sim,b.Team,b.Position,d.attack_range);
                }
                if(creepTarget!=null)
                {
                    RecordDefenseImpact(i,sim,creepTarget.Position,-1,creepTarget.Team,creepTarget.BodyRadius);
                    DamageCreep(creepTarget,d.attack_damage,match:sim);lastHero[i]=-1;repeatedHits[i]=0;
                }
                else if(hi>=0)
                {
                    var h=sim.PlayerAt(hi).Hero;
                    RecordDefenseImpact(i,sim,h.Position,hi,h.Spec.Team);
                    repeatedHits[i]=lastHero[i]==hi?repeatedHits[i]+1:0;lastHero[i]=hi;
                    float mult=Math.Min(d.hero_ramp_max,1f+repeatedHits[i]*d.hero_ramp_per_hit);
                    sim.ApplyLaneDamage(hi,d.attack_damage*mult,b.Team);
                }
                else continue;
                nextDefense[i] = tick + Delay(d.attack_cooldown);
            }
            FlushEconomy(sim);
        }

        // Applied at the end of lane combat, including damage by creeps or towers;
        // a creep yields gold only when its lethal hit was made by a hero.
        internal void FlushEconomy(OfflineSkirmish sim)
        {
            foreach (var c in creeps)
                if(c.Health<=0f&&!c.IsSummon&&c.Kind!=CreepKind.Escort&&c.Kind!=CreepKind.Companion)
                    sim.CreditEconomyCreep(c.Team,c.Position,c.LastHitHero,c.XpMultiplier,c.GoldMultiplier,
                    FullFormation?cfg.nearby_gold_fraction:0f,FullFormation?cfg.nearby_gold_share_bonus:0f,c);
            // Stable compaction, same visitation order: no per-tick delegate.
            int keep=0;
            for(int i=0;i<creeps.Count;i++)
            {
                var c=creeps[i];
                if(c.Health>0f){creeps[keep++]=c;continue;}
                if(c.IsSummon)activeSummons--;
            }
            if(keep<creeps.Count)creeps.RemoveRange(keep,creeps.Count-keep);
            if(creepDeathCues!=null)
                for(int i=creepDeathCues.Count-1;i>=0;i--)
                    if(sim.TickIndex-creepDeathCues[i].Tick>MatchMotion.TickRate*2)creepDeathCues.RemoveAt(i);
            for (int i = 0; i < towerRewarded.Length; i++)
            {
                if (towerRewarded[i]) continue;
                var tower = Objectives.BuildingAt(i);
                if (tower.Health > 0f) continue;
                towerRewarded[i] = true;
                sim.CreditEconomyTower(1 - tower.Team);
            }
        }

        private Vector2 Goal(int team, Vector2 position, float lane)
        {
            int idx = NearestBuilding(team, position, float.PositiveInfinity, lane, true);
            if (idx < 0) idx = NearestBuilding(team, position, float.PositiveInfinity, 0f, true);
            return idx < 0 ? position : Objectives.BuildingAt(idx).Position;
        }

        private int NearestBuilding(int team, Vector2 position, float range, float lane = 0, bool coreFirst = false, int route = -1)
        {
            int found = -1;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var b = Objectives.BuildingAt(i);
                if (b.Team == team || b.Health <= 0 || Objectives.IsProtected(i) ||
                    (!b.IsCore && (route >= 0 ? b.Route != route : lane != 0 && Math.Sign(b.Position.X) != lane))) continue;
                if (coreFirst && b.IsCore) return i;
                float dist = Edge(position, b.Position, radii[i]);
                if (dist < range || (found < 0 && dist == range)) { found = i; range = dist; }
            }
            return found;
        }

        private int NearestCreep(int team, Vector2 position, float range, int route = -1, OfflineSkirmish? match = null)
        {
            int found = -1;
            for (int i = 0; i < creeps.Count; i++)
            {
                var c = creeps[i];
                if (c.Team == team || c.Health <= 0f || (route>=0&&c.Route!=route&&!c.IsSummon))continue;
                float dist = Edge(position,c.Position,c.BodyRadius);
                if ((dist < range || (found < 0 && dist == range)) &&
                    (match?.UsesTeamVision != true || match.CanSeePoint(team,c.Position,c.BodyRadius)))
                { found = i; range = dist; }
            }
            return found;
        }

        internal float StructureSightRadius(int index)
        {
            var cfg=Objectives.BuildingAt(index).IsCore?core:tower;
            return cfg.vision_range>0f?cfg.vision_range:cfg.attack_range;
        }

        internal bool StructureReveals(int team, Vector2 position, float radius, MatchMotion? motion = null)
        {
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var b = Objectives.BuildingAt(i);
                var cfg = b.IsCore ? core : tower;
                float vision=motion!=null && cfg.vision_range>0f?cfg.vision_range:cfg.attack_range;
                if (b.Team == team && b.Health > 0f && Edge(b.Position, position, radius) <= vision &&
                    (motion==null || motion.ClearSight(b.Position,position)))
                    return true;
            }
            return false;
        }

        private int NearestHero(OfflineSkirmish sim,int team,Vector2 position,float range,float lane=0f,int route=-1)
        {
            int found = -1;
            for (int i = 0; i < sim.PlayerCount; i++)
            {
                var p = sim.PlayerAt(i);
                if(!p.Alive||p.Hero.Spec.Team==team||(lane!=0f&&Math.Sign(p.Hero.Position.X)!=lane))continue;
                float dist=Edge(position,p.Hero.Position,p.Hero.Spec.BodyRadius);
                if(!(dist<range||(found<0&&dist==range)))continue;
                if(route>=0&&routes[route].DistanceTo(p.Hero.Position)>routes[route].width*.5f+cfg.pursuit_extra)continue;
                if(!sim.CanSeeHero(team,i))continue;
                found=i;range=dist;
            }
            return found;
        }

        private static float Edge(Vector2 from, Vector2 to, float radius) =>
            Math.Max(0f, Vector2.Distance(from, to) - radius);
        private static uint Delay(float seconds) => (uint)Math.Max(1f, MathF.Ceiling(seconds * MatchMotion.TickRate));
    }
}

namespace Rubezh.Simulation
{
    public sealed partial class LaneCombat
    {
        private struct WaveHold
        {
            internal uint Birth,Until,Ready;
        }
        private WaveHold[,]? waitingWaves;
        internal bool CallWave(OfflineSkirmish match,int seat)
        {
            if(!match.EnabledTrial(OfflineSkirmish.TeamTrial.Wave)||match.Ended||(uint)seat>=(uint)match.PlayerCount||
               !match.PlayerAt(seat).Alive||match.PositionRole(seat) is not (ArenaRole.Exp or ArenaRole.Mid or ArenaRole.Gold))
                return false;
            int team=match.PlayerAt(seat).Hero.Spec.Team;
            int route=ArenaRoles.Route(match.PositionRole(seat)!.Value);
            uint now=match.TickIndex,birth=NextWaveAfter(now);
            var r=match.TrialRules;
            if(birth<=now||birth-now<r.hold_wave_min||birth-now>r.hold_wave_max||Objectives.LaneBreached(1-team,route)||
                match.Guardian is {LordMode:true} lord&&lord.Reward(team).Remaining>0)return false;
            waitingWaves??=new WaveHold[2,3];
            ref var plan=ref waitingWaves[team,route];
            if(plan.Birth>now||plan.Ready>now)return false;
            plan.Birth=birth;return true;
        }

        private void UpdateHolds(OfflineSkirmish match,uint tick)
        {
            if(waitingWaves==null)return;
            for(int team=0;team<2;team++)
                for(int route=0;route<3;route++)
                {
                    ref var plan=ref waitingWaves[team,route];
                    if(plan.Birth==0||tick<plan.Birth)continue;
                    if(plan.Birth==tick)
                    {
                        if(Objectives.LaneBreached(1-team,route))
                        {plan=default;continue;}
                        plan.Until=tick+(uint)match.TrialRules.hold_wave_ticks;
                        plan.Ready=tick+(uint)match.TrialRules.hold_wave_cooldown;
                    }
                    if(tick>=plan.Until)continue;
                    foreach(var c in creeps)
                    {
                        if(c.Team!=team||c.Route!=route||c.ReviewWave!=plan.Birth||c.Health<=0)continue;
                        if(c.Empowered){plan=default;break;}
                        if(NearestCreep(team,c.Position,cfg.aggro_range,route,match)>=0||
                            NearestHero(match,team,c.Position,cfg.aggro_range,0f,route)>=0||
                            NearestBuilding(team,c.Position,cfg.aggro_range,route:route)>=0)
                        {plan.Until=tick;break;}
                    }
                }
        }
        internal bool Waiting(Creep c,uint tick)=>waitingWaves!=null&&(uint)c.Route<3&&c.ReviewWave>0&&
            waitingWaves[c.Team,c.Route].Birth==c.ReviewWave&&waitingWaves[c.Team,c.Route].Until>tick;

        private struct WardHold
        {
            internal int Owner;
            internal uint Wait,Fire;
        }
        private WardHold[]? heldWards;
        internal bool HoldWard(OfflineSkirmish match,int towerIndex,int seat)
        {
            if(!match.EnabledTrial(OfflineSkirmish.TeamTrial.Ward)||match.Ended||(uint)towerIndex>=(uint)Objectives.BuildingCount||
                !Objectives.BaseWardPending(towerIndex)||(uint)seat>=(uint)match.PlayerCount)return false;
            var towerAt=Objectives.BuildingAt(towerIndex);var hero=match.PlayerAt(seat);
            if(!hero.Alive||towerAt.Health<=0||hero.Hero.Spec.Team!=towerAt.Team||
                Vector2.Distance(hero.Hero.Position,towerAt.Position)>match.TrialRules.ward_hold_radius)return false;
            heldWards??=new WardHold[Objectives.BuildingCount];
            ref var hold=ref heldWards[towerIndex];
            if(hold.Wait==0)
            {
                hold.Owner=seat;hold.Wait=match.TickIndex+(uint)match.TrialRules.ward_wait_ticks;
                return true;
            }
            if(hold.Owner!=seat||hold.Fire==0)return false;
            hold.Fire=match.TickIndex;return true;
        }
        private bool WardFires(OfflineSkirmish match,int index,bool contact,uint tick)
        {
            if(heldWards==null||heldWards[index].Wait==0)return contact;
            ref var hold=ref heldWards[index];
            var owner=match.PlayerAt(hold.Owner);
            bool nearby=owner.Alive&&Vector2.Distance(owner.Hero.Position, Objectives.BuildingAt(index).Position)<=match.TrialRules.ward_hold_radius;
            if(hold.Fire==0)
            {
                if(tick>=hold.Wait||!nearby){hold=default;return contact;}
                if(contact)hold.Fire=tick+(uint)match.TrialRules.ward_delay_ticks;
            }
            if(hold.Fire==0||nearby&&tick<hold.Fire)return false;
            hold=default;return true;
        }
        public (float Reach,float Push,float Wave,float Lord) WardStats=>
            (tower.attack_range,tower.base_ward_knockback,tower.base_ward_damage_fraction,tower.base_ward_lord_damage_fraction);
    }
}
