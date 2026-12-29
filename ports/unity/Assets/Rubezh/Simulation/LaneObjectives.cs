using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Match rules only: no renderer or transport dependencies.
    public sealed class LaneObjectives
    {
        public readonly struct Building
        {
            public readonly int Team;
            public readonly Vector2 Position;
            public readonly float Health, MaxHealth;
            public readonly bool IsCore, Inner;
            public readonly int Route, Tier;
            public Building(int team, Vector2 position, float health, bool isCore, bool inner, int route = -1, int tier = 0)
                : this(team, position, health, health, isCore, inner, route, tier) { }
            private Building(int team, Vector2 position, float health, float maxHealth, bool isCore, bool inner, int route, int tier)
            {
                Team = team; Position = position; Health = health; MaxHealth = maxHealth;
                IsCore = isCore; Inner = inner; Route = route; Tier = tier;
            }
            internal Building WithHealth(float value) => new Building(Team, Position, value, MaxHealth, IsCore, Inner, Route, Tier);
        }

        public readonly struct WaveSpawn
        {
            public readonly int Team, Route, Slot;
            public readonly float Lane, Health, DamageMultiplier;
            public readonly Vector2 Position;
            public WaveSpawn(int team, float lane, Vector2 position, float health, float multiplier, int route = 0, int slot = 0)
            {
                Team = team; Route = route; Slot = slot; Lane = lane; Position = position;
                Health = health; DamageMultiplier = multiplier;
            }
        }

        private readonly Building[] buildings;
        private readonly bool gates;
        private readonly float heroWithoutWave, towerCreepDamage, coreCreepDamage, earlyGuardSeconds, earlyGuardMultiplier;
        private readonly float outerShieldSeconds,outerShieldHp,innerGuardBefore,innerGuardSeconds,innerGuardMultiplier,baseWardBefore;
        private readonly uint[] innerGuardThrough,baseWardPulseTick,coreRepairAt;
        private readonly uint repairDelay,repairInterval;
        private readonly float repairFraction,coreWithoutWave;
        private readonly bool[] baseWardPending;
        public float GuardFraction(int index,uint tick)=>innerGuardThrough[index]>tick&&innerGuardSeconds>0f?
            (innerGuardThrough[index]-tick)/(innerGuardSeconds*MatchMotion.TickRate):0f;
        internal bool BaseWardPending(int index)=>baseWardPending[index];
        public uint BaseWardPulseTick(int index)=>baseWardPulseTick[index];
        internal bool TriggerBaseWard(int index,uint tick)
        {
            if(frozen||!baseWardPending[index]||buildings[index].Health<=0f)return false;
            baseWardPending[index]=false;baseWardPulseTick[index]=tick;return true;
        }
        private readonly float[] shields;
        public float ShieldAt(int index,uint tick)=>tick/(float)MatchMotion.TickRate<outerShieldSeconds?shields[index]:0f;
        public float ShieldFraction(int index,uint tick)=>outerShieldHp>0f?ShieldAt(index,tick)/outerShieldHp:0f;
        public int? Winner { get; private set; }
        private bool frozen;
        // A timeout may be a draw and has no destroyed core. Keep the
        // physical state immutable without synthesizing a destruction.
        internal void Freeze()=>frozen=true;
        internal event Action<int>? BuildingDestroyed;
        public int BuildingCount => buildings.Length;
        public Building BuildingAt(int index) => buildings[index];

        public LaneObjectives(IEnumerable<Building> buildings, bool gates, float heroWithoutWave,
            float towerCreepDamage, float coreCreepDamage, float earlyGuardSeconds, float earlyGuardMultiplier,
            float outerShieldSeconds=0f,float outerShieldHp=0f,float innerGuardBefore=0f,
            float innerGuardSeconds=0f,float innerGuardMultiplier=1f,float baseWardBefore=0f,
            float repairDelaySec=0f,float repairIntervalSec=0f,float repairFraction=0f,float? coreWithoutWave=null)
        {
            if(!(repairFraction>=0f&&repairFraction<=1f&&repairDelaySec>=0f&&repairDelaySec<=1200f&&
                 repairIntervalSec>=0f&&repairIntervalSec<=1200f) ||
                (repairFraction>0f&&(repairDelaySec<1f/MatchMotion.TickRate||repairIntervalSec<1f/MatchMotion.TickRate)))
                throw new ArgumentException("Invalid core recovery timing or fraction.");
            this.buildings = new List<Building>(buildings).ToArray();
            this.gates = gates; this.heroWithoutWave = heroWithoutWave;
            this.coreWithoutWave=coreWithoutWave??heroWithoutWave;
            repairDelay=SkillTiming.Ticks(repairDelaySec);
            repairInterval=SkillTiming.Ticks(repairIntervalSec);
            this.repairFraction=repairFraction;
            coreRepairAt=new uint[this.buildings.Length];
            this.towerCreepDamage = towerCreepDamage; this.coreCreepDamage = coreCreepDamage;
            this.earlyGuardSeconds = earlyGuardSeconds; this.earlyGuardMultiplier = earlyGuardMultiplier;
            this.outerShieldSeconds=outerShieldSeconds;this.outerShieldHp=outerShieldHp;
            this.innerGuardBefore=innerGuardBefore;this.innerGuardSeconds=innerGuardSeconds;
            this.innerGuardMultiplier=innerGuardMultiplier;this.baseWardBefore=baseWardBefore;
            shields=new float[this.buildings.Length];
            innerGuardThrough=new uint[this.buildings.Length];
            baseWardPending=new bool[this.buildings.Length];baseWardPulseTick=new uint[this.buildings.Length];
            if(outerShieldSeconds>0f&&outerShieldHp>0f)
                for(int i=0;i<shields.Length;i++)
                {
                    var b=this.buildings[i];
                    if(!b.IsCore&&b.Route>=0&&b.Tier==0&&b.Health>0f)shields[i]=outerShieldHp;
                }
        }

        // Only called while constructing an isolated local scenario. Preserve
        // indices for renderers and targeting without counting any destruction.
        internal void KeepCentreTowers(bool keep)
        {
            for(int i=0;i<buildings.Length;i++)
            {
                var b=buildings[i];
                if(b.IsCore||keep&&b.Route==1&&b.Tier==0)continue;
                buildings[i]=b.WithHealth(0);
                shields[i]=0;
            }
        }
        internal float NextRepairAmount(int index)
        {
            var core=buildings[index];
            return core.IsCore&&core.Health>0&&coreRepairAt[index]!=0?
                Math.Min(core.MaxHealth-core.Health,core.MaxHealth*repairFraction):0f;
        }
        internal uint CoreRepairAt(int index)=>coreRepairAt[index];

        // Runs after all damage in a simulation tick. A hit on a scheduled
        // recovery tick cancels that pulse and starts a fresh quiet period.
        internal void RepairCore(int index,uint tick)
        {
            uint at=coreRepairAt[index];
            if(frozen||at==0||tick<at||Winner.HasValue)return;
            var b=buildings[index];
            if(!b.IsCore||b.Health<=0f)return;
            float hp=Math.Min(b.MaxHealth,b.Health+b.MaxHealth*repairFraction);
            buildings[index]=b.WithHealth(hp);
            coreRepairAt[index]=hp<b.MaxHealth?tick+repairInterval:0;
        }

        // A lane is breached only when all three of its actual towers have fallen.
        public bool LaneBreached(int team,int route)
        {
            int count=0;
            foreach(var b in buildings)
                if(b.Team==team&&!b.IsCore&&b.Route==route)
                {count++;if(b.Health>0f)return false;}
            return count==3;
        }

        // Avoid allocating a captured predicate on every building check
        // (including non-core minion candidates). No change to gate order.
        private bool HasAssignedLane(int team)
        {
            foreach(var b in buildings)
                if(b.Team==team&&b.Route>=0)return true;
            return false;
        }

        public bool IsProtected(int index)
        {
            var target = buildings[index];
            if (!gates) return false;
            if (target.Route >= 0 && !target.IsCore)
            {
                foreach (var b in buildings)
                    if (b.Team == target.Team && !b.IsCore && b.Route == target.Route &&
                        b.Tier < target.Tier && b.Health > 0f) return true;
                return false;
            }
            if (target.IsCore && HasAssignedLane(target.Team))
            {
                // Core unlocks when at least one full lane is breached.
                for (int route = 0; route < 3; route++)
                    if(LaneBreached(target.Team,route))return false;
                return true;
            }
            if (!target.IsCore && !target.Inner) return false;
            foreach (var b in buildings)
                if (b.Team == target.Team && !b.IsCore && b.Inner == target.IsCore && b.Health > 0f)
                    return true;
            return false;
        }

        public float Hit(int index,int attackerTeam,float rawDamage,bool byCreep,bool alliedCreepNearby,uint tick)=>
            Hit(index,attackerTeam,rawDamage,byCreep,alliedCreepNearby,tick,out _);
        internal float Hit(int index, int attackerTeam, float rawDamage, bool byCreep, bool alliedCreepNearby, uint tick,out float shieldDamage,bool directSiege=false)
        {
            shieldDamage=0f;
            var target = buildings[index];
            if (frozen || Winner.HasValue || target.Team == attackerTeam || target.Health <= 0f || IsProtected(index) ||
                !(rawDamage > 0f) || float.IsInfinity(rawDamage)) return 0f;
            float amount = rawDamage;
            if(!directSiege)
            {
                if(byCreep)amount*=target.IsCore?coreCreepDamage:towerCreepDamage;
                else if(!alliedCreepNearby)amount*=target.IsCore?coreWithoutWave:heroWithoutWave;
                if(outerShieldHp<=0f&&!target.IsCore&&tick/(float)MatchMotion.TickRate<earlyGuardSeconds)amount*=earlyGuardMultiplier;
                if(innerGuardThrough[index]>tick)amount*=innerGuardMultiplier;
            }
            shieldDamage=Math.Min(amount,ShieldAt(index,tick));
            if(shieldDamage>0f){shields[index]-=shieldDamage;amount-=shieldDamage;}
            var applied = Math.Min(amount, target.Health);
            buildings[index] = target.WithHealth(target.Health - applied);
            if(target.IsCore&&applied>0f&&repairFraction>0f)
                coreRepairAt[index]=applied<target.Health?tick+repairDelay:0;
            if (buildings[index].Health == 0f)
            {
                if(target.IsCore)Winner=attackerTeam;
                else if(target.Route>=0)
                {
                    float seconds=tick/(float)MatchMotion.TickRate;
                    for(int i=0;i<buildings.Length;i++)
                    {
                        var next=buildings[i];
                        if(next.Team!=target.Team||next.IsCore||next.Route!=target.Route||
                            next.Tier!=target.Tier+1||next.Health<=0f)continue;
                        if(target.Tier==0&&seconds<innerGuardBefore&&innerGuardSeconds>0f)
                            innerGuardThrough[i]=tick+SkillTiming.Ticks(innerGuardSeconds);
                        if(target.Tier==1&&seconds<baseWardBefore)baseWardPending[i]=true;
                    }
                }
                BuildingDestroyed?.Invoke(index);
            }
            return applied+shieldDamage;
        }

        public static bool IsWaveTick(uint tick, float firstSeconds, float intervalSeconds)
        {
            var first = Math.Round(firstSeconds * MatchMotion.TickRate, MidpointRounding.AwayFromZero);
            var interval = Math.Round(intervalSeconds * MatchMotion.TickRate, MidpointRounding.AwayFromZero);
            return interval > 0 && tick >= first && (tick - first) % interval == 0;
        }

        internal static float WavePower(uint tick,float lateStart,float latePerMinute,float lateMax)
        {
            float late=tick/(float)MatchMotion.TickRate-lateStart;
            return late>0f&&latePerMinute>0f?Math.Min(lateMax,1f+late*latePerMinute/60f):1f;
        }

        public static void FillWave(List<WaveSpawn> destination, IReadOnlyList<float> lanes, int perLane,
            float gap, float offset, float laneFraction, float coreZ, Vector2 halfExtent, float margin,
            float baseHealth, uint tick, float lateStart, float latePerMinute, float lateMax)
        {
            destination.Clear();
            if (perLane <= 0) return;
            float power=WavePower(tick,lateStart,latePerMinute,lateMax);
            var limit = halfExtent - new Vector2(margin);
            for (int team = 0; team < 2; team++)
            {
                float forward = team == 0 ? 1f : -1f;
                for (int route = 0; route < Math.Max(1, lanes.Count); route++)
                {
                    float lane = lanes.Count > 0 ? lanes[route] : 0f;
                    for (int slot = 0; slot < perLane; slot++)
                    {
                        var pos = new Vector2((slot - (perLane - 1) * 0.5f) * gap + lane * laneFraction,
                            (offset - coreZ) * forward);
                        destination.Add(new WaveSpawn(team, Math.Sign(lane), Vector2.Clamp(pos, -limit, limit),
                            baseHealth * power, power, route, slot));
                    }
                }
            }
        }
    }
}
