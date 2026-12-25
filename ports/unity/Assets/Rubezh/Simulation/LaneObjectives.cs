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
        public int? Winner { get; private set; }
        internal event Action<int>? BuildingDestroyed;
        public int BuildingCount => buildings.Length;
        public Building BuildingAt(int index) => buildings[index];

        public LaneObjectives(IEnumerable<Building> buildings, bool gates, float heroWithoutWave,
            float towerCreepDamage, float coreCreepDamage, float earlyGuardSeconds, float earlyGuardMultiplier)
        {
            this.buildings = new List<Building>(buildings).ToArray();
            this.gates = gates; this.heroWithoutWave = heroWithoutWave;
            this.towerCreepDamage = towerCreepDamage; this.coreCreepDamage = coreCreepDamage;
            this.earlyGuardSeconds = earlyGuardSeconds; this.earlyGuardMultiplier = earlyGuardMultiplier;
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
            if (target.IsCore && Array.Exists(buildings, b => b.Team == target.Team && b.Route >= 0))
            {
                // Core unlocks when at least one full lane is breached.
                for (int route = 0; route < 3; route++)
                {
                    bool any = false, standing = false;
                    foreach (var b in buildings)
                        if (b.Team == target.Team && b.Route == route && !b.IsCore)
                        { any = true; if (b.Health > 0f) standing = true; }
                    if (any && !standing) return false;
                }
                return true;
            }
            if (!target.IsCore && !target.Inner) return false;
            foreach (var b in buildings)
                if (b.Team == target.Team && !b.IsCore && b.Inner == target.IsCore && b.Health > 0f)
                    return true;
            return false;
        }

        public float Hit(int index, int attackerTeam, float rawDamage, bool byCreep, bool alliedCreepNearby, uint tick)
        {
            var target = buildings[index];
            if (Winner.HasValue || target.Team == attackerTeam || target.Health <= 0f || IsProtected(index) ||
                !(rawDamage > 0f) || float.IsInfinity(rawDamage)) return 0f;
            float amount = rawDamage;
            if (byCreep) amount *= target.IsCore ? coreCreepDamage : towerCreepDamage;
            else if (!alliedCreepNearby) amount *= heroWithoutWave;
            if (!target.IsCore && tick / (float)MatchMotion.TickRate < earlyGuardSeconds)
                amount *= earlyGuardMultiplier;
            var applied = Math.Min(amount, target.Health);
            buildings[index] = target.WithHealth(target.Health - applied);
            if (buildings[index].Health == 0f)
            {
                if (target.IsCore) Winner = attackerTeam;
                BuildingDestroyed?.Invoke(index);
            }
            return applied;
        }

        public static bool IsWaveTick(uint tick, float firstSeconds, float intervalSeconds)
        {
            var first = Math.Round(firstSeconds * MatchMotion.TickRate, MidpointRounding.AwayFromZero);
            var interval = Math.Round(intervalSeconds * MatchMotion.TickRate, MidpointRounding.AwayFromZero);
            return interval > 0 && tick >= first && (tick - first) % interval == 0;
        }

        public static void FillWave(List<WaveSpawn> destination, IReadOnlyList<float> lanes, int perLane,
            float gap, float offset, float laneFraction, float coreZ, Vector2 halfExtent, float margin,
            float baseHealth, uint tick, float lateStart, float latePerMinute, float lateMax)
        {
            destination.Clear();
            if (perLane <= 0) return;
            float late = tick / (float)MatchMotion.TickRate - lateStart;
            float power = late > 0f && latePerMinute > 0f ? Math.Min(lateMax, 1f + late * latePerMinute / 60f) : 1f;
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
