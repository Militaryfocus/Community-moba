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
        internal readonly struct TemporaryBarrier
        {
            internal readonly MapMotion.Circle Body;
            internal readonly uint ExpiresAt;
            internal TemporaryBarrier(MapMotion.Circle body,uint expires){Body=body;ExpiresAt=expires;}
        }
        private readonly List<TemporaryBarrier> temporaryBarriers=new List<TemporaryBarrier>();
        internal IReadOnlyList<TemporaryBarrier> TemporaryBarriers=>temporaryBarriers;
        private readonly Vector2 halfExtent;
        private readonly float margin;
        private MapMotion.BotDetour[]? botDetours;
        private MapMotion.Circle[] visionObstacles=Array.Empty<MapMotion.Circle>();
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
                var next = MoveHeroBody(hero.Position, step, hero.Spec.BodyRadius);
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
            RebuildObstacles();
            return true;
        }

        private void RebuildObstacles()
        {
            int count=temporaryBarriers.Count;
            foreach(bool active in activeObstacles)if(active)count++;
            var remaining=new MapMotion.Circle[count];int at=0;
            for(int i=0;i<authoredObstacles.Length;i++)if(activeObstacles[i])remaining[at++]=authoredObstacles[i];
            foreach(var temporary in temporaryBarriers)remaining[at++]=temporary.Body;
            obstacles=remaining;RefreshObstacleChannels();
            if(botDetours!=null)foreach(var detour in botDetours)detour.Reset();
        }

        // Legal public geometry, not an engine collider. A cast on an
        // occupied or spawn footprint never creates an invisible body.
        internal bool FitsBarrierGeometry(Vector2 center,float radius)
        {
            if(!constrainedMap || temporaryBarriers.Count>=16 || !IsBodyLegal(center,radius))return false;
            foreach(var h in spawns)if(OverlapsBody(h.Position,h.Spec.BodyRadius,center,radius+.1f))return false;
            return true;
        }

        internal bool TryAddTemporaryBarrier(MapMotion.Circle body,uint expires,uint now)
        {
            if(expires<=now||!body.BlocksMovement||body.IsDecorative||!FitsBarrierGeometry(body.Center,body.Radius))return false;
            foreach(var h in heroes)if(OverlapsBody(h.Position,h.Spec.BodyRadius,body.Center,body.Radius+.03f))return false;
            temporaryBarriers.Add(new TemporaryBarrier(body,expires));RebuildObstacles();return true;
        }

        internal bool RemoveTemporaryBarrier(Vector2 center,uint expiry)
        {
            for(int i=0;i<temporaryBarriers.Count;i++)
            {
                var old=temporaryBarriers[i];
                if(old.Body.Center!=center||old.ExpiresAt!=expiry)continue;
                temporaryBarriers.RemoveAt(i);RebuildObstacles();return true;
            }
            return false;
        }
        internal void ExpireTemporaryBarriers(uint now)
        {
            bool changed=false;
            for(int i=temporaryBarriers.Count-1;i>=0;i--)
                if(temporaryBarriers[i].ExpiresAt<=now){temporaryBarriers.RemoveAt(i);changed=true;}
            if(changed)RebuildObstacles();
        }
        internal void ClearTemporaryBarriers()
        {
            if(temporaryBarriers.Count==0)return;
            temporaryBarriers.Clear();RebuildObstacles();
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
            visionObstacles=Array.FindAll(obstacles,o=>o.BlocksVision);
            hasVisionBlockers=visionObstacles.Length!=0;
            hasProjectileBlockers=Array.Exists(obstacles,o=>o.BlocksProjectile);
        }

        internal bool HasVisionBlockers => hasVisionBlockers;
        internal bool ClearSight(Vector2 from,Vector2 to)
        {
            if(!hasVisionBlockers)return true;
            float left=Math.Min(from.X,to.X), right=Math.Max(from.X,to.X);
            float bottom=Math.Min(from.Y,to.Y), top=Math.Max(from.Y,to.Y);
            foreach(var wall in visionObstacles)
            {
                if(wall.Center.X+wall.Radius<left || wall.Center.X-wall.Radius>right ||
                   wall.Center.Y+wall.Radius<bottom || wall.Center.Y-wall.Radius>top)continue;
                if(!float.IsPositiveInfinity(MapMotion.SegmentEntry(from,to,wall.Center,wall.Radius)))return false;
            }
            return true;
        }
        // A route preview may use fixed map geometry, but a temporary wall
        // belongs only to the teams currently able to observe it.
        internal bool CanWalkKnown(Func<int,Vector2,float,bool> visible,int team,Vector2 from,Vector2 to,float body)
        {
            var bound=halfExtent-new Vector2(Math.Max(margin,body));
            if(Math.Abs(to.X)>bound.X||Math.Abs(to.Y)>bound.Y)return false;
            for(int n=0;n<obstacles.Length;n++)
            {
                var o=obstacles[n];
                if(!o.BlocksMovement)continue;
                float r=o.Radius+body-.0001f;
                if(o.Center.X+r<Math.Min(from.X,to.X)||o.Center.X-r>Math.Max(from.X,to.X)||
                   o.Center.Y+r<Math.Min(from.Y,to.Y)||o.Center.Y-r>Math.Max(from.Y,to.Y))continue;
                if(float.IsPositiveInfinity(MapMotion.SegmentEntry(from,to,o.Center,r)))continue;
                if(n>=obstacles.Length-temporaryBarriers.Count&&!visible(team,o.Center,o.Radius))continue;
                return false;
            }
            return true;
        }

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

        internal uint BlockedTicks(int index) => botDetours?[index].BlockedTicks ?? 0;
        internal void ResetBotSteering(int index) => botDetours?[index].Reset();

        public HeroState[] CopyHeroes() => (HeroState[])heroes.Clone();

        // An imported or forcibly displaced body may already be inside a temporary segment.
        // Derive the exception from this body's current overlap, so leaving, respawning or
        // expiring a segment cannot leak permission into another tick, hero or projectile.
        private Vector2 MoveHeroBody(Vector2 position,Vector2 step,float body)
        {
            if(temporaryBarriers.Count==0)return MoveOtherBody(position,step,body);
            int first=obstacles.Length-temporaryBarriers.Count;
            for(int i=first;i<obstacles.Length;i++)
            {
                var hit=obstacles[i];
                if(!OverlapsBody(position,body,hit.Center,hit.Radius-.0001f))continue;
                // Keep all static geometry and every unrelated barrier. Restrict any
                // escape to the original side; walking through the wall stays forbidden.
                var exit=EmergencyExit(position,step,body,hit);
                var remaining=new MapMotion.Circle[obstacles.Length-1];
                Array.Copy(obstacles,remaining,i);
                Array.Copy(obstacles,i+1,remaining,i,remaining.Length-i);
                var next=MapMotion.MoveConstrained(position,exit,body,remaining,halfExtent,margin);
                return Vector2.Dot(next-position,position-hit.Center)<-.000001f?position:next;
            }
            return MoveOtherBody(position,step,body);
        }
        internal static Vector2 EmergencyExit(Vector2 position,Vector2 step,float body,MapMotion.Circle wall)
        {
            var radial=position-wall.Center;
            if(radial.LengthSquared()>=(wall.Radius+body)*(wall.Radius+body)||radial.LengthSquared()<1e-10f)return step;
            float inward=Vector2.Dot(radial,step);
            return inward<0?step-radial*(inward/radial.LengthSquared()):step;
        }

        internal Vector2 MoveOtherBody(Vector2 position, Vector2 step, float body) =>
            constrainedMap ? MapMotion.MoveConstrained(position, step, body, obstacles, halfExtent, margin) :
            MapMotion.Move(position, step, body, obstacles, halfExtent, margin);

        internal Vector2 MoveSummonedBody(Vector2 from,Vector2 direction,float step,float body,MapMotion.BotDetour detour,int intent)
        {
            float distance=direction.Length();
            if(distance<.000001f)return from;
            var wanted=direction/distance;
            var steered=detour.Steer(from,wanted,step,intent,body,obstacles,halfExtent-new Vector2(Math.Max(margin,body)+.1f),false);
            if(steered.LengthSquared()>.000001f)
            {
                var to=MoveOtherBody(from,Vector2.Normalize(steered)*Math.Min(step,distance),body);
                detour.Observe(to,steered,step);return to;
            }
            detour.Observe(from,steered,step);return from;
        }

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
            for (var i = 0; i < count; i++) position = MoveHeroBody(position, step, hero.Spec.BodyRadius);
            return position;
        }

        internal void DashHero(int index, Vector2 dir, float distance, MapMotion.AbilityTravel travel=MapMotion.AbilityTravel.GroundSlide)
        {
            var hero = heroes[index];
            heroes[index] = new HeroState(hero.Spec, DashDestination(index, dir, distance, travel), MathF.Atan2(dir.Y, dir.X));
        }

        // Forced displacement uses a ground trace, not a phase dash;
        // it preserves facing and never crosses a blocking wall.
        internal Vector2 ForceOtherBody(Vector2 position,Vector2 direction,float distance,float body)
        {
            var end=MapMotion.AbilityDestination(position,direction,distance,body,obstacles,halfExtent,margin,MapMotion.AbilityTravel.GroundStop);
            if(IsBodyLegal(end,body))return end;
            var bound=halfExtent-new Vector2(Math.Max(margin,body));
            return MapMotion.RepairDisplacement(position,end,direction,body,obstacles,bound);
        }
        internal void FaceHero(int index, Vector2 direction)
        {
            if(direction.LengthSquared()<.000001f)return;
            var h=heroes[index];heroes[index]=new HeroState(h.Spec,h.Position,MathF.Atan2(direction.Y,direction.X));
        }
        internal void ForceHero(int index,Vector2 direction,float distance)
        {
            var h=heroes[index];var end=ForceOtherBody(h.Position,direction,distance,h.Spec.BodyRadius);
            heroes[index]=new HeroState(h.Spec,end,h.Facing);ResetBotSteering(index);
        }
        internal Vector2 HalfExtent => halfExtent;
        internal float Margin => margin;

        internal HeroState HeroAt(int index) => heroes[index];

        // Initial placement for a fresh local exercise. Resolve an occupied
        // location near a wall to a legal point without moving a map collider.
        internal void PracticePlace(int index,Vector2 point,Vector2 direction)
        {
            var h=heroes[index];
            for(int ring=0;ring<=10;ring++)
                for(int arc=0;arc<12;arc++)
                {
                    float angle=arc*(MathF.PI/6f);
                    var p=point+new Vector2(MathF.Cos(angle),MathF.Sin(angle))*(ring*.3f);
                    if(!IsBodyLegal(p,h.Spec.BodyRadius))continue;
                    heroes[index]=new HeroState(h.Spec,p,MathF.Atan2(direction.Y,direction.X));
                    ResetBotSteering(index);return;
                }
            ResetHero(index);
        }
        internal void ResetHero(int index) => heroes[index] = spawns[index];

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
