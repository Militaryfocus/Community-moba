using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Movement-only authoritative slice. Do not expose it directly as an online snapshot:
    // fog and team-scoped visibility will be applied by the server's view layer.
    public sealed class MatchMotion
    {
        public const int TickRate = 30;
        public const int TeamSize = 5;
        private const float StepSeconds = 1f / TickRate;
        private readonly HeroState[] heroes;
        private readonly HeroState[] spawns;
        private MapMotion.Circle[] obstacles;
        private readonly MapMotion.Circle[] authoredObstacles;
        private readonly bool[] activeObstacles;
        private readonly Vector2 halfExtent;
        private readonly float margin;
        private MapMotion.BotDetour[]? botDetours;
        private bool constrainedMap, hasVisionBlockers, hasProjectileBlockers;

        public uint TickIndex { get; private set; }

        public readonly struct HeroSpec
        {
            public readonly int Id, Team;
            public readonly float Slot, MaxHealth, MoveSpeed, BodyRadius;

            public HeroSpec(int id, int team, float slot, float maxHealth, float moveSpeed, float bodyRadius)
            {
                if (id <= 0 || (team != 0 && team != 1) || !Finite(slot) ||
                    !(maxHealth > 0) || !Finite(maxHealth) || !(moveSpeed >= 0) ||
                    !Finite(moveSpeed) || !(bodyRadius > 0) || !Finite(bodyRadius))
                    throw new ArgumentOutOfRangeException(nameof(id), "Invalid hero spawn specification.");
                Id = id;
                Team = team;
                Slot = slot;
                MaxHealth = maxHealth;
                MoveSpeed = moveSpeed;
                BodyRadius = bodyRadius;
            }
        }

        public readonly struct HeroState
        {
            public readonly HeroSpec Spec;
            public readonly Vector2 Position;
            public readonly float Facing;

            public HeroState(HeroSpec spec, Vector2 position, float facing)
            {
                Spec = spec;
                Position = position;
                Facing = facing;
            }
        }

        public MatchMotion(IReadOnlyList<HeroSpec> roster, IReadOnlyList<MapMotion.Circle> staticObstacles,
            Vector2 halfExtent, float margin, float spawnZ, float spawnSpacing, float spawnX = 0f)
        {
            if (roster.Count != 2 * TeamSize)
                throw new ArgumentException("Expected 5 heroes on each side.", nameof(roster));
            if (!Finite(spawnX) || spawnX < 0f || !Finite(spawnZ) || !(spawnZ > 0) || !Finite(spawnSpacing) || !(spawnSpacing > 0))
                throw new ArgumentOutOfRangeException(nameof(spawnZ));

            obstacles = new MapMotion.Circle[staticObstacles.Count];
            for (var i = 0; i < obstacles.Length; i++)
                obstacles[i] = staticObstacles[i];
            authoredObstacles=(MapMotion.Circle[])obstacles.Clone();
            activeObstacles=new bool[obstacles.Length];
            for(int i=0;i<activeObstacles.Length;i++)activeObstacles[i]=true;
            RefreshObstacleChannels();
            this.halfExtent = halfExtent;
            this.margin = margin;
            heroes = new HeroState[roster.Count];
            var left = 0;
            var ids = new HashSet<int>();
            var slots = new HashSet<(int, float)>();
            for (var i = 0; i < roster.Count; i++)
            {
                var hero = roster[i];
                if (hero.Id <= 0 || !ids.Add(hero.Id) || !slots.Add((hero.Team, hero.Slot)))
                    throw new ArgumentException("Invalid or duplicate hero ID or slot.", nameof(roster));
                if (hero.Team == 0)
                    left++;
                var inward = Vector2.Normalize(new Vector2(spawnX, spawnZ));
                var cross = new Vector2(inward.Y, -inward.X);
                float sign = hero.Team == 0 ? -1f : 1f;
                // Both factions contest the same world-relative EXP/Gold
                // routes. Reflect spawn rows across the neutral objective axis.
                var position = sign * new Vector2(spawnX, spawnZ) +
                    cross * (hero.Slot * spawnSpacing);
                heroes[i] = new HeroState(hero, position, MathF.Atan2(-sign * inward.Y, -sign * inward.X));
            }

            if (left != TeamSize)
                throw new ArgumentException("Teams are unbalanced.", nameof(roster));
            Array.Sort(heroes, (a, b) => a.Spec.Id.CompareTo(b.Spec.Id));
            spawns = (HeroState[])heroes.Clone();
        }

        public void Advance(IReadOnlyDictionary<int, Vector2> inputs, IReadOnlyList<float>? speedFactors = null)
        {
            for (var i = 0; i < heroes.Length; i++)
            {
                var hero = heroes[i];
                if (!inputs.TryGetValue(hero.Spec.Id, out var direction) ||
                    !Finite(direction.X) || !Finite(direction.Y))
                    continue;

                // Bound huge finite components without overflowing the squared norm.
                var largest = MathF.Max(MathF.Abs(direction.X), MathF.Abs(direction.Y));
                if (largest > 1f)
                    direction /= largest;
                var lengthSquared = direction.LengthSquared();
                if (lengthSquared > 1f || largest > 1f)
                    direction /= MathF.Sqrt(lengthSquared);
                if (lengthSquared <= 0.000001f)
                    continue;

                var step = direction * hero.Spec.MoveSpeed * StepSeconds * (speedFactors == null ? 1f : speedFactors[i]);
                var next = MoveOtherBody(hero.Position, step, hero.Spec.BodyRadius);
                heroes[i] = new HeroState(hero.Spec, next, MathF.Atan2(direction.Y, direction.X));
            }
            TickIndex++;
        }

        internal void EnableConstrainedMap()
        {
            foreach(var spawn in spawns)
            {
                var bound=halfExtent-new Vector2(Math.Max(margin,spawn.Spec.BodyRadius));
                if(!MapMotion.Legal(spawn.Position,spawn.Spec.BodyRadius,obstacles,bound))
                    throw new ArgumentException($"Invalid spawn footprint for hero {spawn.Spec.Id}.");
            }
            constrainedMap = true;
        }

        // Only the owning match decides which obstacle was destroyed.
        // MatchMotion remains a transport/lanes-independent movement layer.
        internal void RemoveObstacle(Vector2 center,float radius) => SetObstacleActive(center,radius,false);

        // A respawning body must return to its original solver order, without
        // reviving any other destroyed bodies or accumulating duplicates.
        internal bool SetObstacleActive(Vector2 center,float radius,bool active)
        {
            if(!constrainedMap)return false;
            int body=Array.FindIndex(authoredObstacles,o=>o.IsDestructible &&
                Vector2.DistanceSquared(o.Center,center)<.000001f &&
                MathF.Abs(o.Radius-radius)<.0001f);
            if(body<0 || activeObstacles[body]==active)return false;
            activeObstacles[body]=active;
            var remaining=new MapMotion.Circle[obstacles.Length+(active?1:-1)];
            int at=0;
            for(int i=0;i<authoredObstacles.Length;i++)
                if(activeObstacles[i])remaining[at++]=authoredObstacles[i];
            obstacles=remaining;
            RefreshObstacleChannels();
            return true;
        }

        internal static bool OverlapsBody(Vector2 position,float bodyRadius,Vector2 center,float radius)
        {
            float reach=bodyRadius+radius;
            return Vector2.DistanceSquared(position,center)<reach*reach;
        }

        internal void RepairHeroOverlap(int index,Vector2 center,float radius)
        {
            var h=heroes[index];
            if(!OverlapsBody(h.Position,h.Spec.BodyRadius,center,radius))return;
            heroes[index]=new HeroState(h.Spec,MoveOtherBody(h.Position,Vector2.Zero,h.Spec.BodyRadius),h.Facing);
            ResetBotSteering(index);
        }

        private void RefreshObstacleChannels()
        {
            hasVisionBlockers=Array.Exists(obstacles,o=>o.BlocksVision);
            hasProjectileBlockers=Array.Exists(obstacles,o=>o.BlocksProjectile);
        }

        internal bool HasVisionBlockers => hasVisionBlockers;
        internal bool ClearSight(Vector2 from,Vector2 to) => !hasVisionBlockers || MapMotion.ClearSight(from,to,obstacles);
        internal float ProjectileEntry(Vector2 from,Vector2 to,float radius) =>
            hasProjectileBlockers ? MapMotion.ProjectileEntry(from,to,radius,obstacles) : float.PositiveInfinity;

        internal Vector2 SteerBot(int index, Vector2 direction, float factor, int intent, bool stationaryOnly=false)
        {
            if (botDetours == null)
            {
                botDetours = new MapMotion.BotDetour[heroes.Length];
                for (int i = 0; i < botDetours.Length; i++) botDetours[i] = new MapMotion.BotDetour();
            }
            var h = heroes[index];
            return botDetours[index].Steer(h.Position,direction,h.Spec.MoveSpeed*StepSeconds*factor,
                intent,h.Spec.BodyRadius,obstacles,halfExtent-new Vector2(Math.Max(margin,h.Spec.BodyRadius)+.1f),stationaryOnly);
        }

        internal void ObserveBotSteering(int index, Vector2 direction, float factor)
        {
            var h=heroes[index];
            botDetours?[index].Observe(h.Position,direction,h.Spec.MoveSpeed*StepSeconds*factor);
        }

        internal void ResetBotSteering(int index) => botDetours?[index].Reset();

        public HeroState[] CopyHeroes() => (HeroState[])heroes.Clone();

        internal Vector2 MoveOtherBody(Vector2 position, Vector2 step, float body) =>
            constrainedMap ? MapMotion.MoveConstrained(position, step, body, obstacles, halfExtent, margin) :
            MapMotion.Move(position, step, body, obstacles, halfExtent, margin);

        internal Vector2 MoveOtherBodyWithinLeash(Vector2 position,Vector2 step,float body,Vector2 center,float leash) =>
            MapMotion.MoveWithinLeash(position,step,body,obstacles,halfExtent,margin,center,leash);

        internal bool IsBodyLegal(Vector2 position,float body) =>
            MapMotion.Legal(position,body,obstacles,halfExtent-new Vector2(Math.Max(margin,body)));

        // Original Godot dash walks the collision solver in steps of no more than half a metre.
        internal Vector2 DashDestination(int index, Vector2 direction, float distance,
            MapMotion.AbilityTravel travel=MapMotion.AbilityTravel.GroundSlide)
        {
            if(constrainedMap && travel!=MapMotion.AbilityTravel.GroundSlide)
            {
                var actor=heroes[index];
                return MapMotion.AbilityDestination(actor.Position,direction,distance,actor.Spec.BodyRadius,obstacles,halfExtent,margin,travel);
            }
            const float maximumSolverStep = .5f;
            var count = Math.Max(1, (int)Math.Ceiling(distance / maximumSolverStep));
            var step = direction * (distance / count);
            var hero = heroes[index];
            var position = hero.Position;
            for (var i = 0; i < count; i++) position = MoveOtherBody(position, step, hero.Spec.BodyRadius);
            return position;
        }

        internal void DashHero(int index, Vector2 dir, float distance, MapMotion.AbilityTravel travel=MapMotion.AbilityTravel.GroundSlide)
        {
            var hero = heroes[index];
            heroes[index] = new HeroState(hero.Spec, DashDestination(index, dir, distance, travel), MathF.Atan2(dir.Y, dir.X));
        }

        internal Vector2 HalfExtent => halfExtent;
        internal float Margin => margin;

        internal HeroState HeroAt(int index) => heroes[index];

        internal void ResetHero(int index) => heroes[index] = spawns[index];

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
