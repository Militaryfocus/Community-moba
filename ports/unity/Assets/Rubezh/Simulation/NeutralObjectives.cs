#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // One deterministic host for both neutral encounters. No renderer or transport dependencies.
    public sealed class NeutralObjectives
    {
        public enum CampPhase { Guard, Chase, Windup, Return, SpawnPending, Dead }
        public enum CampKind { LegacyHeal, LegacyHaste, Minor, Purple, Orange, Small, Special }
        [Serializable] public sealed class RiverBot
        {
            public float min_hp_frac = 0f, join_radius = 0f, approach_notice_sec = 0f, rally_radius = 0f;
            public int join_limit = 0;
        }
        [Serializable] public sealed class RiverData
        {
#pragma warning disable CS0649
            public float first_sec, interval_sec, last_sec, body_radius, hp, attack_range, damage, cooldown_sec, blink_sec;
            public float reward_xp, shield, shield_sec, reward_radius, contest_radius;
            public int contest_min_team;
            public bool coordinated_turtle;
            public int turtle_max_spawns;
            public float turtle_respawn_sec,lord_earliest_sec,turtle_contest_grace_sec,turtle_quiet_sec;
            public float turtle_hp_mult,turtle_attack_range,turtle_chase_speed,turtle_leash_radius,turtle_return_speed,turtle_windup_sec,turtle_damage;
            public float turtle_team_shield,turtle_killer_shield,turtle_buff_sec,turtle_recharge_sec;
            public float turtle_adaptive_base,turtle_adaptive_per_level,turtle_adaptive_scale;

            public RiverBot? bot;
#pragma warning restore CS0649
        }
        [Serializable] public sealed class CampData
        {
#pragma warning disable CS0649
            public float body_radius, hp, damage, bite_range, engage_radius, leash_radius, chase_speed, return_speed;
            public float windup_sec, recovery_sec, attack_half_deg, respawn_sec, heal_ratio, haste_mult, haste_sec, return_max_sec;
            public float minor_hp_mult, minor_damage_mult, minor_respawn_sec;
            public float initial_spawn_sec,buff_respawn_sec,small_respawn_sec,special_respawn_sec;
            public float buff_duration_sec,purple_cooldown_mult,orange_damage,orange_slow_mult,orange_slow_sec,special_gold;
            public float invasion_until_sec,invasion_damage_mult,jungle_extent,jungle_center_margin,jungle_lane_margin;
            public float retribution_base,retribution_per_minute,retribution_scale,retribution_range,retribution_cooldown_sec;
            public int retribution_events;
            public float retribution_duration,retribution_hero_damage,retribution_speed_min,retribution_speed_max,
                retribution_attack_min,retribution_attack_max,retribution_drain,retribution_bonus_health;

#pragma warning restore CS0649
        }
        public readonly struct CampSite
        {
            public readonly Vector2 Center;
            public readonly Vector2[] Members;
            public readonly CampKind Kind;
            public bool Haste=>Kind==CampKind.LegacyHaste;
            public bool Minor=>Kind==CampKind.Minor||Kind==CampKind.Small;
            public bool Typed=>Kind>=CampKind.Purple;
            public bool SmallBody=>Minor||Kind==CampKind.Special;
            public CampSite(Vector2 center,Vector2[] members,bool haste,bool minor=false)
            {
                if(haste&&minor)throw new ArgumentException("Minor camp cannot grant haste.");
                Center=center;Members=members;Kind=minor?CampKind.Minor:haste?CampKind.LegacyHaste:CampKind.LegacyHeal;
            }
            public CampSite(Vector2 center,Vector2[] members,CampKind kind)
            {
                if(!Enum.IsDefined(typeof(CampKind),kind))throw new ArgumentException("Unknown neutral camp type.");
                Center=center;Members=members;Kind=kind;
            }
            public static CampSite FromReward(Vector2 center,Vector2[] members,string reward)=>new CampSite(center,members,reward switch
            {
                "heal"=>CampKind.LegacyHeal,"haste"=>CampKind.LegacyHaste,"minor"=>CampKind.Minor,
                "purple"=>CampKind.Purple,"orange"=>CampKind.Orange,"small"=>CampKind.Small,"special"=>CampKind.Special,
                _=>throw new ArgumentException("Unknown neutral camp reward.")
            });
        }
        public sealed class Monster
        {
            public Vector2 Position { get; internal set; }
            public Vector2 Home { get; }
            public float Radius { get; }
            public float Health { get; internal set; }
            public float MaxHealth { get; }
            public bool Alive => Health > 0;
            public CampPhase Phase { get; internal set; }
            public float Facing { get; internal set; }
            public uint ImpactAt { get; internal set; }
            public uint RespawnAt { get; internal set; }
            public uint InitialSpawnAt {get;internal set;}
            internal uint ReturnAt, CooldownAt;
            internal int TargetId = -1;
            internal Monster(Vector2 p, float radius, float health)
            {
                Position = Home = p; Radius = radius; Health = MaxHealth = health;
            }
        }

        private readonly RiverData river;
        private readonly CampData camps;
        private readonly List<uint> spawnTicks = new List<uint>();
        private readonly Vector2[] riverSites;
        private readonly CampSite[] sites;
        private readonly List<Monster> monsters = new List<Monster>();
        private readonly List<int> siteOf = new List<int>();
        private readonly Dictionary<int, uint> hasteUntil = new Dictionary<int, uint>();
        private readonly Dictionary<int,uint> retributionReady=new Dictionary<int,uint>();
        public bool RetributionEnabled=>typedCamps&&camps.retribution_base>0f;
        public uint RetributionReadyAt(int hero)=>retributionReady.TryGetValue(hero,out uint ready)?ready:0;
        public float RetributionDamage(uint tick)=>(camps.retribution_base+camps.retribution_per_minute*(tick/(60u*MatchMotion.TickRate)))*camps.retribution_scale;
        internal CampData RetributionRules=>camps;
        internal bool TryRetribution(OfflineSkirmish match,int hero,bool lethalOnly,CombatTarget choice=default)
        {
            if(!choice.Valid||!RetributionEnabled||match.Ended||hero<0||hero>=match.PlayerCount||!match.PlayerAt(hero).Alive||
                match.PositionRole(hero)!=ArenaRole.Jungle||match.TickIndex<RetributionReadyAt(hero))return false;
            var actor=match.PlayerAt(hero).Hero;float damage=RetributionDamage(match.TickIndex),range=camps.retribution_range;
            Monster? selected=null;bool lord=false;float nearest=float.PositiveInfinity;int priority=int.MaxValue;
            void Consider(Monster creature,int rank)
            {
                if(!creature.Alive||creature.Phase==CampPhase.Return||(lethalOnly&&creature.Health>damage)||
                    (match.UsesTeamVision&&!match.CanSeePoint(actor.Spec.Team,creature.Position,creature.Radius)))return;
                float distance=ToMonsterEdge(creature,actor);
                if(distance>range||rank>priority||(rank==priority&&distance>=nearest))return;
                nearest=distance;priority=rank;selected=creature;lord=false;
            }
            if(choice.Mode is AttackMode.Auto or AttackMode.Spirit && spirit is {} active)Consider(active,0);
            if(choice.Mode is AttackMode.Auto or AttackMode.Guardian &&
                match.Guardian is {Alive:true} boss&&(!lethalOnly||boss.Health<=damage)&&match.CanSeeGuardian(actor.Spec.Team)&&boss.CanReceive(actor))
            {
                float distance=Math.Max(0f,Vector2.Distance(actor.Position,boss.Position)-boss.Radius);
                if(distance<=range&&(priority>0||distance<nearest)){lord=true;selected=null;priority=0;nearest=distance;}
            }
            // Bots can secure a lethal boss above, but must not spend that
            // same cooldown on a camp just before a contested spawn nearby.
            if(lethalOnly && priority!=0)
            {
                uint deadline=match.TickIndex+Duration(camps.retribution_cooldown_sec);
                float radius=RiverTactics?.join_radius??camps.retribution_range;
                bool Near(Vector2 pit)=>Vector2.DistanceSquared(actor.Position,pit)<=radius*radius;
                if(NextSpiritPosition(match.TickIndex,camps.retribution_cooldown_sec) is {} site&&Near(site)||
                    match.Guardian is {} late&&Near(late.Position)&&(late.Alive||late.NextSpawn<=deadline))return false;
            }
            for(int i=0;i<monsters.Count;i++)
                if((choice.Mode==AttackMode.Auto||choice.Mode==AttackMode.Camp&&choice.Id==i)&&CanHitCamp(i,actor))Consider(monsters[i],1);
            bool accepted=lord?match.Guardian!.ReceiveHit(match,actor,damage):
                selected!=null?TryAttackObjective(match,actor,selected,range,damage):
                match.TryLaneRetribution(hero,choice,range,damage,lethalOnly);
            if(!accepted)return false;
            retributionReady[hero]=match.TickIndex+Duration(camps.retribution_cooldown_sec);
            return true;
        }

        private readonly Dictionary<int,uint> purpleUntil=new Dictionary<int,uint>(),orangeUntil=new Dictionary<int,uint>(),
            orangeSlowUntil=new Dictionary<int,uint>();
        private readonly int[] kills = new int[2];
        private readonly int firstSite;
        private readonly float campXp;
        private readonly bool typedCamps;
        private readonly bool coordinatedTurtle;
        private uint turtleNext,turtleLastEngaged,lordReadyAt;
        private bool turtleFinished;
        private readonly Dictionary<int,uint> turtleBuffUntil=new Dictionary<int,uint>(),turtleQuietSince=new Dictionary<int,uint>();
        public bool CoordinatedTurtle=>coordinatedTurtle;
        public float TurtleAttackRange=>river.turtle_attack_range;
        public bool TurtleFinished=>coordinatedTurtle&&turtleFinished;
        public uint LordForecastAt=>coordinatedTurtle?lordReadyAt:0u;
        public uint TurtleNextSpawn=>coordinatedTurtle?turtleNext:next<spawnTicks.Count?spawnTicks[next]:0u;
        public uint TurtleBuffUntil(int hero)=>turtleBuffUntil.TryGetValue(hero,out uint end)?end:0u;
        public uint TurtleQuietSince(int hero)=>turtleQuietSince.TryGetValue(hero,out uint quiet)?quiet:0u;
        internal bool CanSpawnLord(uint tick)=>!coordinatedTurtle||(turtleFinished&&tick>=lordReadyAt);
        internal void MarkCombat(int hero,uint tick)
        {
            if(hero>=0&&tick<TurtleBuffUntil(hero))turtleQuietSince[hero]=tick;
        }
        internal void MarkCombat(OfflineSkirmish match,MatchMotion.HeroState hero)=>MarkCombat(Find(match,hero.Spec.Id,false),match.TickIndex);
        internal float TurtleAdaptiveAttack(OfflineSkirmish match,int hero)
        {
            return match.TickIndex<TurtleBuffUntil(hero)&&match.ActiveNeutralShield(hero)>0f?
                (river.turtle_adaptive_base+river.turtle_adaptive_per_level*(match.Economy?.Level(hero)??1))*river.turtle_adaptive_scale:0f;
        }

        private int next;
        private bool contested;
        private Monster? spirit;
        public Monster? Spirit => spirit;
        public uint SpiritBlinkUntil { get; private set; }
        public int SpiritSpawns => next;
        public int SpiritContests { get; private set; }
        public int SpiritKills(int team) => kills[team];
        public int CampKills { get; private set; }
        // Fixed geography only. The spawn order and live monster stay private.
        internal Vector2 SpiritBasinCenter => (riverSites[0]+riverSites[1])*.5f;
        internal float WatchLeash=>river.turtle_leash_radius;
        internal float WatchCampLeash=>camps.leash_radius;
        internal bool NearSpiritSite(Vector2 position,float clearance)
        {
            foreach(var site in riverSites)
                if(Vector2.DistanceSquared(site,position)<(clearance+river.body_radius)*(clearance+river.body_radius))return true;
            return false;
        }
        private readonly int[] campBalances=new int[MatchMotion.TeamSize*2];
        private (int Holder,int Recipient,CampKind Kind,uint At)? splitAward;
        public (int Holder,int Recipient)? RecentSplitAward(OfflineSkirmish match)
        {
            if(match.Ended||splitAward is not {} a||match.TickIndex-a.At>=3*MatchMotion.TickRate||
                !match.PlayerAt(a.Holder).Alive||match.PlayerAt(a.Holder).Hero.Spec.Team!=match.LocalTeam||
                (a.Kind==CampKind.Purple?PurpleUntil(a.Holder):OrangeUntil(a.Holder))<=match.TickIndex)return null;
            return(a.Holder,a.Recipient);
        }
        private uint[,]? witnessedCamp;
        private bool[,]? witnessedDeath;
        public int MonsterSite(int monster)=>siteOf[monster];

        // Learn the scheduled return only from a confirmed final kill. Never
        // inspect a hidden respawn timer to fill a missing observation.
        public uint SeenCampReturn(OfflineSkirmish match,int site)
        {
            if(witnessedCamp==null||(uint)site>=(uint)sites.Length)return 0;
            uint at=witnessedCamp[match.LocalTeam,site];
            if(at!=0&&at<=match.TickIndex)
                for(int n=0;n<monsters.Count;n++)
                    if(siteOf[n]==site&&monsters[n].Alive&&match.CanSeePoint(match.LocalTeam,
                        monsters[n].Position,monsters[n].Radius))return 0;
            return at;
        }
        public bool LastVisibleBuffMember(OfflineSkirmish match,int monster)
        {
            if((uint)monster>=(uint)monsters.Count||witnessedDeath==null)return false;
            var target=monsters[monster];
            if(!target.Alive||!match.CanSeePoint(match.LocalTeam,target.Position,target.Radius)||
                KindAt(monster) is not (CampKind.Purple or CampKind.Orange))return false;
            for(int j=0;j<monsters.Count;j++)
                if(j!=monster&&siteOf[j]==siteOf[monster]&&!witnessedDeath[match.LocalTeam,j])return false;
            return true;
        }

        // Opt-in comparison host only. The token remains bound to one original
        // grant, and transferring the remaining lifetime grants no kill credit.
        private struct BuffGrant
        {
            internal uint Awarded,Until;
            internal bool Offered;
            internal int To;
        }
        private BuffGrant[,]? transfers;
        internal void EnableTransfers(OfflineSkirmish match)
        {
            if(match.TickIndex!=0||!match.BotScrimmage||match.IsRecordingReplay||transfers!=null||!match.EnabledTrial(OfflineSkirmish.TeamTrial.Buff))
                throw new InvalidOperationException("Use an unrecorded local experiment.");
            transfers=new BuffGrant[match.PlayerCount,2];
            match.TeamDamage+=(attacker,victim)=>
            {
                if((uint)victim>=(uint)match.PlayerCount)return;
                for(int from=0;from<match.PlayerCount;from++)
                    for(int color=0;color<2;color++)
                        if(transfers[from,color].Offered&&(from==victim||transfers[from,color].To==victim))
                            transfers[from,color]=default;
            };
        }
        private bool ValidOffer(OfflineSkirmish match,int from,int to,int color,BuffGrant g)
        {
            if((uint)from>=(uint)match.PlayerCount||(uint)to>=(uint)match.PlayerCount||from==to||
                match.Ended||g.Until<=match.TickIndex||match.TickIndex-g.Awarded>=(uint)match.TrialRules.transfer_ticks)return false;
            var owner=match.PlayerAt(from);var recipient=match.PlayerAt(to);
            return owner.Alive&&recipient.Alive&&owner.Hero.Spec.Team==recipient.Hero.Spec.Team&&
                Vector2.Distance(owner.Hero.Position,recipient.Hero.Position)<=match.TrialRules.transfer_radius&&
                (color==0?PurpleUntil(from):OrangeUntil(from))==g.Until&&
                (color==0?PurpleUntil(to):OrangeUntil(to))<=match.TickIndex;
        }
        internal bool TransferBuff(OfflineSkirmish match,int from,int to,CampKind kind,bool accept)
        {
            if(transfers==null||(uint)from>=(uint)match.PlayerCount||kind is not (CampKind.Purple or CampKind.Orange))return false;
            int color=kind==CampKind.Purple?0:1;ref var grant=ref transfers[from,color];
            if(!ValidOffer(match,from,to,color,grant)||grant.Offered!=accept)return false;
            if(!accept){grant.Offered=true;grant.To=to;return true;}
            if(grant.To!=to)return false;
            var buffs=color==0?purpleUntil:orangeUntil;
            buffs.Remove(from);buffs[to]=grant.Until;grant=default;return true;
        }
        private void UpdateTransfers(OfflineSkirmish match)
        {
            if(transfers==null)return;
            for(int from=0;from<match.PlayerCount;from++)
                for(int color=0;color<2;color++)
                {
                    var g=transfers[from,color];
                    if(g.Offered&&!ValidOffer(match,from,g.To,color,g))transfers[from,color]=default;
                }
        }
        public int CampSiteCount => sites.Length;
        public Vector2 CampSitePosition(int index) => sites[index].Center;
        public CampKind CampSiteKind(int index)=>sites[index].Kind;
        public bool IsHasteCamp(int monsterIndex) => sites[siteOf[monsterIndex]].Haste;
        public bool IsMinorCamp(int monsterIndex) => sites[siteOf[monsterIndex]].Minor;
        public CampKind KindAt(int monsterIndex)=>sites[siteOf[monsterIndex]].Kind;
        public uint PurpleUntil(int hero)=>purpleUntil.TryGetValue(hero,out uint end)?end:0;
        public uint OrangeUntil(int hero)=>orangeUntil.TryGetValue(hero,out uint end)?end:0;
        public uint OrangeSlowUntil(int hero)=>orangeSlowUntil.TryGetValue(hero,out uint end)?end:0;
        public float PurpleCooldownFactor(int hero,uint tick)=>tick<PurpleUntil(hero)?camps.purple_cooldown_mult:1f;
        internal float OrangeHeroDamage(int hero,uint tick)=>tick<OrangeUntil(hero)?camps.orange_damage:0f;
        // The camp region rule is public map geometry, not an estimate of
        // monster positions or visibility. Apply to the actual recipient.
        public float InvasionDamageFactor(OfflineSkirmish match,int hero,uint tick)
        {
            if(!typedCamps||tick>=SkillTiming.Ticks(camps.invasion_until_sec)||match.Lanes==null)return 1f;
            var subject=match.PlayerAt(hero).Hero;
            return match.Lanes.InEnemyJungle(subject.Spec.Team,subject.Position,camps.jungle_extent,
                camps.jungle_center_margin,camps.jungle_lane_margin)?camps.invasion_damage_mult:1f;
        }
        internal void ClearOrangeSlow(int target)=>orangeSlowUntil.Remove(target);
        internal void OrangeHit(OfflineSkirmish match,int attacker,int target)
        {
            if(attacker==target||match.SpellImmune(target)||match.SpellSprinting(target)||match.TickIndex>=OrangeUntil(attacker)||!match.PlayerAt(target).Alive||
                match.PlayerAt(attacker).Hero.Spec.Team==match.PlayerAt(target).Hero.Spec.Team)return;
            orangeSlowUntil[target]=Math.Max(OrangeSlowUntil(target),match.TickIndex+Duration(camps.orange_slow_sec));
        }
        // A single camp label avoids overlapping two labels for the paired monsters.
        public int ClosestActiveCamp(Vector2 observer, float radius,OfflineSkirmish? match=null,int team=0)
        {
            if (!(radius > 0) || float.IsInfinity(radius)) return -1;
            float best = radius * radius;
            int index = -1;
            for (int i = 0; i < monsters.Count; i++)
            {
                var m = monsters[i];
                if (!m.Alive || m.Phase == CampPhase.Return) continue;
                if(match?.UsesTeamVision==true && !match.CanSeePoint(team,m.Position,m.Radius))continue;
                float distance = Vector2.DistanceSquared(observer, m.Position);
                if (distance > best || (index >= 0 && distance == best) || float.IsNaN(distance)) continue;
                best = distance;
                index = i;
            }
            return index;
        }
        public float CampBiteRange => camps.bite_range;
        public float CampAttackHalfAngle => camps.attack_half_deg;
        public IReadOnlyList<Monster> Monsters => monsters;
        internal RiverBot? RiverTactics { get; set; }
        public Action<int, float>? AwardXp { get; set; }
        public Action<int, string>? AwardGold { get; set; }
        public Func<Vector2, Vector2, float, Vector2>? MoveMonster { get; set; }
        private Func<Vector2,Vector2,float,Vector2,float,Vector2>? moveLeashed;

        internal void ConfigureMotion(MatchMotion motion,bool constrained)
        {
            MoveMonster=motion.MoveOtherBody;
            if(!constrained)return;
            // Homes are also the return/respawn endpoints. Validate once
            // against all currently present solids, including the boss.
            for(int i=0;i<monsters.Count;i++)
            {
                var m=monsters[i];
                if(!motion.IsBodyLegal(m.Home,m.Radius)||!InRange(m.Home,sites[siteOf[i]].Center,camps.leash_radius))
                    throw new ArgumentException("Illegal neutral camp home.");
            }
            foreach(var site in riverSites)
                if(!motion.IsBodyLegal(site,river.body_radius))
                    throw new ArgumentException("Illegal spirit spawn.");
            moveLeashed=motion.MoveOtherBodyWithinLeash;
        }
        public Func<int, bool>? CanSeeHero { get; set; }

        public NeutralObjectives(RiverData river, Vector2[] riverSites, CampData camps, CampSite[] sites,
            int seed, float campXp)
        {
            if (riverSites.Length != 2 || !(river.hp > 0 && river.body_radius > 0 &&
                river.first_sec > 0 && river.interval_sec > 0 && river.last_sec >= river.first_sec &&
                river.attack_range > 0 && river.damage > 0 && river.cooldown_sec > 0 && river.contest_min_team > 0))
                throw new ArgumentException("Missing River Spirit balance or sites.");
            if (!(camps.hp > 0 && camps.body_radius > 0 && camps.chase_speed > 0 &&
                camps.return_speed > 0 && camps.leash_radius > 0 && camps.respawn_sec > 0) || sites.Length == 0)
                throw new ArgumentException("Missing neutral camp balance or sites.");
            this.river = river; this.riverSites = riverSites; this.camps = camps;
            this.sites = sites; this.campXp = campXp;
            foreach(var site in sites)if(site.Typed)typedCamps=true;
            if(typedCamps&&(!(camps.invasion_until_sec>0f&&camps.invasion_until_sec<=1200f&&
                camps.invasion_damage_mult>=1f&&camps.invasion_damage_mult<=2f&&camps.jungle_extent>0f&&camps.jungle_extent<=100f&&
                camps.jungle_center_margin>=0f&&camps.jungle_center_margin<=10f&&camps.jungle_lane_margin>=0f&&camps.jungle_lane_margin<=5f&&
                camps.retribution_base>0f&&camps.retribution_base<=10000f&&camps.retribution_per_minute>=0f&&camps.retribution_per_minute<=1000f&&
                camps.retribution_scale>0f&&camps.retribution_scale<=2f&&camps.retribution_range>0f&&camps.retribution_range<=10f&&
                camps.retribution_cooldown_sec>0f&&camps.retribution_cooldown_sec<=120f)))
                throw new ArgumentException("Invalid jungle territory rules.");
            if(typedCamps&&camps.retribution_events!=0&&!(camps.retribution_events>0&&camps.retribution_events<=40&&
                camps.retribution_duration>=1f&&camps.retribution_duration<=camps.retribution_cooldown_sec&&
                camps.retribution_hero_damage>0f&&camps.retribution_hero_damage<=500f&&
                camps.retribution_speed_min>0f&&camps.retribution_speed_min<=camps.retribution_speed_max&&camps.retribution_speed_max<=3f&&
                camps.retribution_attack_min>0f&&camps.retribution_attack_min<=camps.retribution_attack_max&&camps.retribution_attack_max<=100f&&
                camps.retribution_drain>0f&&camps.retribution_drain<=500f&&camps.retribution_bonus_health>=0f&&camps.retribution_bonus_health<=1f))
                throw new ArgumentException("Invalid jungle spell progression.");
            coordinatedTurtle=typedCamps&&river.coordinated_turtle;
            if(coordinatedTurtle&&(!(river.turtle_max_spawns>=1&&river.turtle_max_spawns<=4&&
                river.first_sec>0f&&river.turtle_respawn_sec>0f&&river.lord_earliest_sec>river.first_sec&&
                river.turtle_contest_grace_sec>=0f&&river.turtle_contest_grace_sec<=120f&&river.turtle_quiet_sec>0f&&
                river.turtle_hp_mult>0f&&river.turtle_attack_range>0f&&river.turtle_chase_speed>0f&&river.turtle_leash_radius>river.turtle_attack_range&&
                river.turtle_return_speed>0f&&river.turtle_windup_sec>0f&&river.turtle_damage>0f&&
                river.turtle_team_shield>0f&&river.turtle_killer_shield>=river.turtle_team_shield&&river.turtle_buff_sec>0f&&
                river.turtle_recharge_sec>0f&&river.turtle_adaptive_base>=0f&&river.turtle_adaptive_per_level>=0f&&
                river.turtle_adaptive_scale>0f&&river.turtle_adaptive_scale<=2f)))
                throw new ArgumentException("Invalid coordinated Turtle rules.");
            firstSite=coordinatedTurtle?0:(seed%riverSites.Length+riverSites.Length)%riverSites.Length;
            turtleNext=coordinatedTurtle?Duration(river.first_sec):0u;
            lordReadyAt=coordinatedTurtle?Duration(river.lord_earliest_sec):0u;
            var first = SkillTiming.Ticks(river.first_sec);
            var interval = Math.Max(1u, SkillTiming.Ticks(river.interval_sec));
            var last = SkillTiming.Ticks(river.last_sec);
            for (var when = first; when < last; when += interval) spawnTicks.Add(when);
            spawnTicks.Add(last);
            for (int site = 0; site < sites.Length; site++)
            {
                if (sites[site].Members.Length == 0) throw new ArgumentException("Empty neutral camp.");
                if(sites[site].Typed&&(!(camps.initial_spawn_sec>0f&&camps.initial_spawn_sec<=120f&&
                    camps.buff_respawn_sec>0f&&camps.buff_respawn_sec<=600f&&camps.small_respawn_sec>0f&&camps.small_respawn_sec<=600f&&
                    camps.special_respawn_sec>0f&&camps.special_respawn_sec<=600f&&camps.buff_duration_sec>0f&&camps.buff_duration_sec<=300f&&
                    camps.purple_cooldown_mult>0f&&camps.purple_cooldown_mult<=1f&&camps.orange_damage>0f&&camps.orange_damage<=300f&&
                    camps.orange_slow_mult>0f&&camps.orange_slow_mult<=1f&&camps.orange_slow_sec>0f&&camps.orange_slow_sec<=10f&&
                    camps.special_gold>=0f&&camps.special_gold<=300f)))
                    throw new ArgumentException("Invalid typed camp configuration.");
                if (sites[site].SmallBody && (!(camps.minor_hp_mult > 0f && camps.minor_hp_mult <= 1f) ||
                    !(camps.minor_damage_mult > 0f && camps.minor_damage_mult <= 1f) ||
                    !(camps.minor_respawn_sec > 0f) || float.IsInfinity(camps.minor_respawn_sec)))
                    throw new ArgumentException("Invalid minor camp balance.");
                foreach (var member in sites[site].Members)
                {
                    var monster=new Monster(member,camps.body_radius,camps.hp*(sites[site].SmallBody?camps.minor_hp_mult:1f));
                    if(sites[site].Typed)
                    {
                        monster.InitialSpawnAt=monster.RespawnAt=Duration(camps.initial_spawn_sec);
                        monster.Health=0f;monster.Phase=CampPhase.SpawnPending;
                    }
                    monsters.Add(monster);siteOf.Add(site);
                }
            }
        }

        private static uint Duration(float seconds) => Math.Max(1u, SkillTiming.Ticks(seconds));
        private static float Distance(Vector2 a, Vector2 b) => Vector2.Distance(a, b);
        private static bool InRange(Vector2 a, Vector2 b, float radius) =>
            Vector2.DistanceSquared(a, b) <= radius * radius;
        private static float ToMonsterEdge(Monster creature, MatchMotion.HeroState hero) =>
            Math.Max(0f, Distance(creature.Position, hero.Position) - creature.Radius);
        private static float ToHeroEdge(Monster creature, MatchMotion.HeroState hero) =>
            Math.Max(0f, Distance(creature.Position, hero.Position) - hero.Spec.BodyRadius);
        private static bool ValidDamage(float damage) => damage > 0 && !float.IsInfinity(damage);
        public float MovementMultiplier(int playerIndex,uint tick)=>
            (hasteUntil.TryGetValue(playerIndex,out var end)&&tick<end?camps.haste_mult:1f)*
            (tick<OrangeSlowUntil(playerIndex)?camps.orange_slow_mult:1f);
        public void ClearHaste(int playerIndex)
        {
            hasteUntil.Remove(playerIndex);purpleUntil.Remove(playerIndex);
            orangeUntil.Remove(playerIndex);orangeSlowUntil.Remove(playerIndex);
            turtleBuffUntil.Remove(playerIndex);turtleQuietSince.Remove(playerIndex);
        }
        public Vector2? NextSpiritPosition(uint tick, float notice)
        {
            if(coordinatedTurtle)
            {
                if(turtleFinished)return null;
                // Public announced pit, never the hidden live body's current position.
                if(turtleNext==0&&next>0)return riverSites[(firstSite+next-1)%riverSites.Length];
                if(turtleNext==0||turtleNext>(ulong)tick+SkillTiming.Ticks(notice))return null;
                return riverSites[(firstSite+next)%riverSites.Length];
            }
            if (next >= spawnTicks.Count || spawnTicks[next] > (ulong)tick + SkillTiming.Ticks(notice)) return null;
            return riverSites[(firstSite + next) % riverSites.Length];
        }

        internal void BeginTick(OfflineSkirmish match)
        {
            UpdateTransfers(match);
            uint tick = match.TickIndex;
            if(coordinatedTurtle)
            {
                uint cutoff=Duration(river.lord_earliest_sec);
                if(!turtleFinished&&tick>=cutoff)
                {
                    bool contest=spirit is {Alive:true}&&turtleLastEngaged>0&&tick-turtleLastEngaged<Duration(river.turtle_quiet_sec);
                    if(!contest||tick>=cutoff+SkillTiming.Ticks(river.turtle_contest_grace_sec))
                    {
                        if(spirit is {Alive:true} overdue){overdue.Health=0f;overdue.Phase=CampPhase.Dead;}
                        turtleFinished=true;turtleNext=0;lordReadyAt=Math.Max(lordReadyAt,tick);SpiritBlinkUntil=0;
                    }
                    else lordReadyAt=Math.Max(lordReadyAt,tick+1);
                }
                if(!turtleFinished&&turtleNext!=0&&tick>=turtleNext&&(spirit==null||!spirit.Alive)&&tick<cutoff)
                {
                    spirit=new Monster(riverSites[(firstSite+next)%riverSites.Length],river.body_radius,river.hp*river.turtle_hp_mult);
                    turtleNext=0;turtleLastEngaged=0;next++;contested=false;SpiritBlinkUntil=0;
                }
                for(int hero=0;hero<match.PlayerCount;hero++)
                    if(tick<TurtleBuffUntil(hero)&&match.PlayerAt(hero).Alive&&
                        tick>=TurtleQuietSince(hero)+Duration(river.turtle_recharge_sec)&&
                        match.ActiveNeutralShield(hero)<river.turtle_killer_shield)
                        match.GrantNeutralShield(hero,river.turtle_killer_shield,TurtleBuffUntil(hero));
            }
            else if (next < spawnTicks.Count && tick == spawnTicks[next])
            {
                spirit = new Monster(riverSites[(firstSite + next) % riverSites.Length], river.body_radius, river.hp);
                next++;
                contested = false;
                SpiritBlinkUntil = 0;
            }
            for(int n=0;n<monsters.Count;n++)
            {
                var monster=monsters[n];
                if (monster.Alive || monster.RespawnAt == 0 || tick < monster.RespawnAt) continue;
                if(witnessedDeath!=null)witnessedDeath[0,n]=witnessedDeath[1,n]=false;
                monster.Health = monster.MaxHealth;
                monster.Position = monster.Home;
                monster.Phase = CampPhase.Guard;
                monster.RespawnAt = monster.CooldownAt = monster.ImpactAt = 0;
                monster.TargetId = -1;
            }
        }

        internal bool TryAttackObjective(OfflineSkirmish match, MatchMotion.HeroState hero, Monster target, float reach, float damage)
        {
            if (!target.Alive || ToMonsterEdge(target, hero) > reach ||
                (match.UsesTeamVision && !match.CanSeePoint(hero.Spec.Team, target.Position, target.Radius))) return false;
            if (target == spirit) return HitSpirit(match, hero, damage);
            int i = monsters.IndexOf(target);
            return i >= 0 && HitCamp(match, i, hero, damage);
        }

        internal bool TryAutoAttack(OfflineSkirmish match, MatchMotion.HeroState hero, float reach, float damage)
        {
            if (spirit is { Alive: true } target && ToMonsterEdge(target, hero) <= reach &&
                (!match.UsesTeamVision || match.CanSeePoint(hero.Spec.Team, target.Position, target.Radius)))
                return HitSpirit(match, hero, damage);
            int best = -1;
            float closest = reach + 0.0001f;
            for (int i = 0; i < monsters.Count; i++)
            {
                float edge = ToMonsterEdge(monsters[i], hero);
                if (edge >= closest || !CanHitCamp(i, hero) || (match.UsesTeamVision &&
                    !match.CanSeePoint(hero.Spec.Team, monsters[i].Position, monsters[i].Radius))) continue;
                best = i; closest = edge;
            }
            return best >= 0 && HitCamp(match, best, hero, damage);
        }

        internal bool TryBoltHit(OfflineSkirmish match, MatchMotion.HeroState hero, BoltMotion.State bolt,
            BoltMotion.Config config, float maxCenterDistance = float.PositiveInfinity,
            Vector2? segmentStart=null,float wallEntry=float.PositiveInfinity)
        {
            int best = -2;
            if (spirit is { Alive: true } target)
            {
                float distance = BoltMotion.ImpactScore(bolt,config,target.Position,target.Radius,segmentStart,wallEntry);
                if (distance < maxCenterDistance)
                {
                    best = -1;
                    maxCenterDistance = distance;
                }
            }
            for (int i = 0; i < monsters.Count; i++)
            {
                var monster = monsters[i];
                float distance = BoltMotion.ImpactScore(bolt,config,monster.Position,monster.Radius,segmentStart,wallEntry);
                if (distance >= maxCenterDistance || !CanHitCamp(i, hero)) continue;
                best = i; maxCenterDistance = distance;
            }
            return best == -1 ? HitSpirit(match, hero, config.Damage) :
                best >= 0 && HitCamp(match, best, hero, config.Damage);
        }

        internal bool TryAreaDamage(OfflineSkirmish match, MatchMotion.HeroState hero, Vector2 center, float radius, float damage)
        {
            bool hit=spirit is { Alive: true } target && InRange(center, target.Position, radius + target.Radius)
                && HitSpirit(match, hero, damage);
            for (int i = 0; i < monsters.Count; i++)
            {
                var monster = monsters[i];
                if (InRange(center, monster.Position, radius + monster.Radius)) hit|=HitCamp(match, i, hero, damage);
            }
            return hit;
        }

        internal Vector2? AimTarget(OfflineSkirmish match,MatchMotion.HeroState hero)
        {
            if (spirit is { Alive: true } target && ToMonsterEdge(target, hero) <= river.attack_range &&
                (!match.UsesTeamVision || match.CanSeePoint(hero.Spec.Team,target.Position,target.Radius)))
                return target.Position;
            int best = -1;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < monsters.Count; i++)
            {
                float edge = ToMonsterEdge(monsters[i], hero);
                if (!CanHitCamp(i, hero) || edge >= nearest ||
                    (match.UsesTeamVision && !match.CanSeePoint(hero.Spec.Team,monsters[i].Position,monsters[i].Radius))) continue;
                best = i; nearest = edge;
            }
            return best < 0 ? null : monsters[best].Position;
        }

        private bool CanHitCamp(int i, MatchMotion.HeroState hero) => monsters[i].Alive &&
            monsters[i].Phase != CampPhase.Return && InRange(hero.Position, sites[siteOf[i]].Center, camps.leash_radius);

        private bool HitSpirit(OfflineSkirmish match, MatchMotion.HeroState hero, float damage)
        {
            if(match.CoreDestroyed||match.FinalResult!=null)return false;
            if(spirit is not {Alive:true} target||!ValidDamage(damage)||(coordinatedTurtle&&target.Phase==CampPhase.Return))return false;
            MarkCombat(match,hero);
            if(coordinatedTurtle)
            {
                turtleLastEngaged=match.TickIndex;
                if(target.Phase!=CampPhase.Windup){target.TargetId=hero.Spec.Id;target.Phase=CampPhase.Chase;}
            }
            else target.TargetId=hero.Spec.Id;
            SpiritBlinkUntil = match.TickIndex + Duration(river.blink_sec);
            float before=target.Health;
            target.Health = Math.Max(0, target.Health - damage);
            match.AuditNeutralDamage(hero.Spec.Id,before-target.Health);
            if (target.Alive) return true;
            CountContest(match, target.Position);
            SpiritBlinkUntil = 0;
            int team = hero.Spec.Team;
            kills[team]++;
            match.CreditEconomyRiver(team, river.reward_xp);
            AwardGold?.Invoke(team, "river_spirit_team_gold");
            if(coordinatedTurtle)
            {
                target.Phase=CampPhase.Dead;target.TargetId=-1;
                uint tick=match.TickIndex,due=tick+Duration(river.turtle_respawn_sec),cutoff=Duration(river.lord_earliest_sec);
                if(next>=river.turtle_max_spawns||due>=cutoff)
                {
                    turtleFinished=true;turtleNext=0;lordReadyAt=Math.Max(cutoff,due);
                }
                else turtleNext=due;
                int killer=Find(match,hero.Spec.Id,false);
                if(killer>=0)match.CreditJungleObjective(killer);
                bool escort=match.FieldVariant==4 && match.Lanes is { HasThreeRoutes:true };
                if(escort)match.Lanes!.QueueEscort(team);
                uint expires=tick+Duration(river.turtle_buff_sec);
                for(int i=0;i<match.PlayerCount;i++)
                {
                    var p=match.PlayerAt(i);
                    if(!p.Alive||p.Hero.Spec.Team!=team)continue;
                    AwardXp?.Invoke(i,river.reward_xp);
                    if(escort)continue;
                    bool owner=i==killer;
                    match.GrantNeutralShield(i,owner?river.turtle_killer_shield:river.turtle_team_shield,expires);
                    if(owner){turtleBuffUntil[i]=expires;turtleQuietSince[i]=tick;}
                }
                return true;
            }
            for (int i = 0; i < match.PlayerCount; i++)
            {
                var member = match.PlayerAt(i);
                if (!member.Alive || member.Hero.Spec.Team != team) continue;
                AwardXp?.Invoke(i, river.reward_xp);
                if (InRange(member.Hero.Position, target.Position, river.reward_radius))
                    match.GrantNeutralShield(i, river.shield, match.TickIndex + Duration(river.shield_sec));
            }
            return true;
        }

        private bool HitCamp(OfflineSkirmish match, int i, MatchMotion.HeroState hero, float damage)
        {
            if(match.CoreDestroyed||match.FinalResult!=null)return false;
            if (!CanHitCamp(i, hero) || !ValidDamage(damage)) return false;
            var monster = monsters[i];
            MarkCombat(match,hero);
            if (monster.Phase != CampPhase.Windup)
            {
                monster.TargetId = hero.Spec.Id;
                monster.Phase = CampPhase.Chase;
            }
            float before=monster.Health;
            monster.Health = Math.Max(0, monster.Health - damage);
            match.AuditNeutralDamage(hero.Spec.Id,before-monster.Health);
            if (monster.Alive) return true;
            witnessedDeath??=new bool[2,monsters.Count];
            for(int side=0;side<2;side++)
                witnessedDeath[side,i]=!match.UsesTeamVision||match.CanSeePoint(side,monster.Position,monster.Radius);
            monster.Position = monster.Home;
            monster.Phase=sites[siteOf[i]].Typed?CampPhase.Dead:CampPhase.Guard;
            monster.TargetId=-1;
            CampKills++;
            int attacker = Find(match, hero.Spec.Id, false);
            int recipient=-1;
            if (attacker >= 0)
            {
                // Inspect actual credits around this one transaction. The display
                // does not approximate jungle priority from a later position.
                var wallet=match.Economy;
                bool inspect=wallet!=null&&match.PositionRole(attacker)==ArenaRole.Roam&&
                    match.LocalTeam==hero.Spec.Team&&witnessedDeath[match.LocalTeam,i]&&
                    KindAt(i) is CampKind.Purple or CampKind.Orange;
                if(inspect)for(int j=0;j<match.PlayerCount;j++)campBalances[j]=wallet!.TotalGold(j);
                match.CreditEconomyCamp(attacker,monster.Home);
                if(inspect)for(int j=0;j<match.PlayerCount;j++)
                    if(j!=attacker&&wallet!.TotalGold(j)>campBalances[j]&&match.PlayerAt(j).Hero.Spec.Team==hero.Spec.Team)
                    {recipient=j;break;}
                AwardXp?.Invoke(attacker, campXp);
                AwardGold?.Invoke(attacker, "camp_last_hit_gold");
                var player = match.PlayerAt(attacker);
                if (player.Alive && sites[siteOf[i]].Haste)
                    hasteUntil[attacker] = match.TickIndex + Duration(camps.haste_sec);
                else if (player.Alive && sites[siteOf[i]].Kind==CampKind.LegacyHeal)
                    match.GrantNeutralHeal(attacker, match.MaxHealth(attacker) * camps.heal_ratio);
            }
            int site = siteOf[i];
            for (int j = 0; j < monsters.Count; j++)
                if (siteOf[j] == site && monsters[j].Alive) return true;
            var kind=sites[site].Kind;
            if(attacker>=0&&match.PlayerAt(attacker).Alive)
            {
                if(recipient>=0)splitAward=(attacker,recipient,kind,match.TickIndex);
                if(kind==CampKind.Purple)purpleUntil[attacker]=match.TickIndex+Duration(camps.buff_duration_sec);
                else if(kind==CampKind.Orange)orangeUntil[attacker]=match.TickIndex+Duration(camps.buff_duration_sec);
                else if(kind==CampKind.Special)match.Economy?.GrantMapGold(attacker,camps.special_gold);
            }
            float delay=kind switch
            {
                CampKind.Purple or CampKind.Orange=>camps.buff_respawn_sec,
                CampKind.Small=>camps.small_respawn_sec,CampKind.Special=>camps.special_respawn_sec,
                CampKind.Minor=>camps.minor_respawn_sec,_=>camps.respawn_sec
            };
            uint respawn=match.TickIndex+Duration(delay);
            witnessedCamp??=new uint[2,sites.Length];
            for(int side=0;side<2;side++)
                if(witnessedDeath[side,i])witnessedCamp[side,site]=respawn;
            if(transfers!=null&&attacker>=0&&match.PlayerAt(attacker).Alive&&kind is CampKind.Purple or CampKind.Orange)
                transfers[attacker,kind==CampKind.Purple?0:1]=new BuffGrant{Awarded=match.TickIndex,Until=match.TickIndex+Duration(camps.buff_duration_sec)};
            for (int j = 0; j < monsters.Count; j++)
                if (siteOf[j] == site) monsters[j].RespawnAt = respawn;
            return true;
        }

        private static int Find(OfflineSkirmish match, int id, bool living = true)
        {
            if (id < 0) return -1;
            for (int index = 0; index < match.PlayerCount; index++)
            {
                var p = match.PlayerAt(index);
                if (p.Hero.Spec.Id == id && (!living || p.Alive)) return index;
            }
            return -1;
        }

        private void CountContest(OfflineSkirmish match, Vector2 center)
        {
            if (contested) return;
            int blue = 0, red = 0;
            for (int i = 0; i < match.PlayerCount; i++)
            {
                var p = match.PlayerAt(i);
                if (!p.Alive || !InRange(p.Hero.Position, center, river.contest_radius)) continue;
                if (p.Hero.Spec.Team == 0) blue++; else red++;
            }
            if (blue >= river.contest_min_team && red >= river.contest_min_team)
            {
                contested = true;
                SpiritContests++;
            }
        }

        internal void Fight(OfflineSkirmish match)
        {
            if (spirit is { Alive: true } target)
            {
                uint tick = match.TickIndex;
                CountContest(match, target.Position);
                if(coordinatedTurtle)FightTurtle(match,target);
                else
                {
                int victim = Find(match, target.TargetId);
                if (victim >= 0 && tick >= target.CooldownAt && ToHeroEdge(target, match.PlayerAt(victim).Hero) <= river.attack_range)
                {
                    match.ApplyGuardianDamage(victim, river.damage);
                    target.CooldownAt = tick + Duration(river.cooldown_sec);
                }
                }
            }
            for (int i = 0; i < monsters.Count; i++) if (monsters[i].Alive) FightCamp(match, i);
        }

        // A live objective owns its chamber and cannot be replaced by an
        // unrelated clock. Aggro, windup and reset use the existing movement solver.
        private void FightTurtle(OfflineSkirmish match,Monster m)
        {
            uint tick=match.TickIndex;
            if(m.Phase==CampPhase.Guard)return;
            if(m.Phase==CampPhase.Return)
            {
                Vector2 delta=m.Home-m.Position;
                if(delta.LengthSquared()<.04f||tick>=m.ReturnAt+Duration(5f))
                {
                    m.Position=m.Home;m.Health=m.MaxHealth;m.TargetId=-1;m.Phase=CampPhase.Guard;
                    m.ImpactAt=m.CooldownAt=0;return;
                }
                m.Position=Step(m.Position,delta,river.turtle_return_speed,m.Radius);return;
            }
            int target=Find(match,m.TargetId);
            if(target<0||!match.CanNeutralSeeHero(target)||!InRange(match.PlayerAt(target).Hero.Position,m.Home,river.turtle_leash_radius+river.turtle_attack_range)||
                !InRange(m.Position,m.Home,river.turtle_leash_radius+.01f))
            {
                m.Phase=CampPhase.Return;m.ReturnAt=tick;m.TargetId=-1;m.ImpactAt=0;return;
            }
            var h=match.PlayerAt(target).Hero;
            if(m.Phase==CampPhase.Windup)
            {
                if(tick<m.ImpactAt)return;
                m.Phase=CampPhase.Chase;m.ImpactAt=0;m.CooldownAt=tick+Duration(river.cooldown_sec);
                // An actual short-radius slam; each living hero in the area
                // is affected once, with no hidden-target search or reveal.
                for(int i=0;i<match.PlayerCount;i++)
                {
                    var p=match.PlayerAt(i);
                    if(p.Alive&&ToHeroEdge(m,p.Hero)<=river.turtle_attack_range)
                        match.ApplyGuardianDamage(i,river.turtle_damage);
                }
                return;
            }
            Vector2 ray=h.Position-m.Position;
            if(ToHeroEdge(m,h)<=river.turtle_attack_range)
            {
                if(tick>=m.CooldownAt){m.Phase=CampPhase.Windup;m.ImpactAt=tick+Duration(river.turtle_windup_sec);}
                return;
            }
            float len=ray.Length();
            if(len<=.00001f)return;
            m.Facing=MathF.Atan2(ray.Y,ray.X);
            Vector2 deltaMove=ray*(Math.Min(len,river.turtle_chase_speed/MatchMotion.TickRate)/len);
            m.Position=moveLeashed!=null?moveLeashed(m.Position,deltaMove,m.Radius,m.Home,river.turtle_leash_radius):
                Step(m.Position,deltaMove,river.turtle_chase_speed,m.Radius);
            if(!InRange(m.Position,m.Home,river.turtle_leash_radius+.01f))
            {m.Phase=CampPhase.Return;m.ReturnAt=tick;m.TargetId=-1;}
        }

        private Vector2 Step(Vector2 from, Vector2 delta, float speed, float radius,Vector2? leashCenter=null)
        {
            float squared = delta.LengthSquared();
            if (squared <= 0.0000001f) return from;
            float distance = speed / MatchMotion.TickRate;
            if (squared > distance * distance) delta *= distance / MathF.Sqrt(squared);
            if(leashCenter.HasValue&&moveLeashed!=null)
                return moveLeashed(from,delta,radius,leashCenter.Value,camps.leash_radius);
            return MoveMonster?.Invoke(from, delta, radius) ?? (from + delta);
        }

        private void FightCamp(OfflineSkirmish match, int idx)
        {
            var m = monsters[idx];
            var center = sites[siteOf[idx]].Center;
            uint now = match.TickIndex;
            if (m.Phase == CampPhase.Return)
            {
                Vector2 back = m.Home - m.Position;
                float margin = Math.Max(camps.return_speed / MatchMotion.TickRate, .15f);
                if (back.LengthSquared() <= margin * margin || now >= m.ReturnAt + Duration(camps.return_max_sec))
                {
                    m.Position = m.Home; m.Health = m.MaxHealth;
                    m.Phase = CampPhase.Guard; m.CooldownAt = 0; m.TargetId = -1;
                    return;
                }
                var dest = Step(m.Position, back, camps.return_speed, m.Radius);
                if (Vector2.DistanceSquared(dest, m.Position) < .000025f)
                {
                    float rotation = (idx % 2 == 0 ? 1f : -1f) * MathF.PI * .57f;
                    var turned = new Vector2(back.X * MathF.Cos(rotation) - back.Y * MathF.Sin(rotation),
                        back.X * MathF.Sin(rotation) + back.Y * MathF.Cos(rotation));
                    dest = Step(m.Position, turned, camps.return_speed, m.Radius);
                }
                var direction = dest - m.Position;
                m.Facing = MathF.Atan2(direction.Y, direction.X);
                m.Position = dest;
                return;
            }
            int victim = Find(match, m.TargetId);
            if (m.Phase == CampPhase.Windup)
            {
                if (now < m.ImpactAt) return;
                m.ImpactAt = 0; m.Phase = CampPhase.Chase; m.CooldownAt = now + Duration(camps.recovery_sec);
                if (victim < 0) return;
                var h = match.PlayerAt(victim).Hero;
                var ray = h.Position - m.Position;
                float length = ray.Length();
                var facing = new Vector2(MathF.Cos(m.Facing), MathF.Sin(m.Facing));
                if (length - h.Spec.BodyRadius <= camps.bite_range && (length < .001f ||
                    Vector2.Dot(ray, facing) >= length * MathF.Cos(camps.attack_half_deg * (MathF.PI / 180f))))
                    match.ApplyGuardianDamage(victim, camps.damage * (sites[siteOf[idx]].SmallBody ? camps.minor_damage_mult : 1f));
                return;
            }
            if (victim < 0 || !InRange(match.PlayerAt(victim).Hero.Position, center, camps.leash_radius))
            {
                victim = -1;
                float nearest = m.Phase == CampPhase.Guard ? camps.engage_radius : camps.leash_radius;
                for (int i = 0; i < match.PlayerCount; i++)
                {
                    var p = match.PlayerAt(i);
                    if (!p.Alive || CanSeeHero?.Invoke(i) == false) continue;
                    float distance = Distance(p.Hero.Position, center);
                    if (distance >= nearest) continue;
                    victim = i; nearest = distance;
                }
            }
            if (victim < 0 || !InRange(m.Position, center, camps.leash_radius))
            {
                if (m.Phase != CampPhase.Guard)
                {
                    m.Phase = CampPhase.Return; m.ReturnAt = now; m.TargetId = -1;
                }
                return;
            }
            var hTarget = match.PlayerAt(victim).Hero;
            m.Phase = CampPhase.Chase; m.TargetId = hTarget.Spec.Id;
            var towards = hTarget.Position - m.Position;
            if (towards.LengthSquared() > .00001f) m.Facing = MathF.Atan2(towards.Y, towards.X);
            if (ToHeroEdge(m, hTarget) <= camps.bite_range)
            {
                if (now >= m.CooldownAt)
                {
                    m.Phase = CampPhase.Windup;
                    m.ImpactAt = now + Duration(camps.windup_sec);
                }
            }
            else
            {
                if(moveLeashed!=null)
                    m.Position=Step(m.Position,towards,camps.chase_speed,m.Radius,center);
                else
                {
                    var dest=Step(m.Position,towards,camps.chase_speed,m.Radius)-center;
                    float length=dest.Length();
                    m.Position=center+(length>camps.leash_radius?dest*(camps.leash_radius/length):dest);
                }
            }
        }
    }
}
