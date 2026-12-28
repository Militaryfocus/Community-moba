#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class LaneCombat
    {
        public sealed partial class Creep
        {
            internal Creep(int id, int team, int route, float lane, Vector2 point, uint tick,
                CreepData config, FieldRules field, CreepKind kind)
            {
                bool healer = kind == CreepKind.Escort;
                Id = id;
                Team = team;
                Route = route;
                Lane = lane;
                Kind = kind;
                Position = point;
                Facing = team == 0 ? Vector2.UnitY : -Vector2.UnitY;
                Health = MaxHealth = healer ? field.escort_hp : field.satellite_hp;
                BodyRadius = healer ? field.escort_body : config.body_radius;
                AttackRange = healer ? field.escort_radius : config.attack_range;
                MoveSpeed = healer ? field.escort_speed : field.satellite_speed;
                SummonExpiresAt = tick + SkillTiming.Ticks(field.escort_life);
                NextAttack = tick;
            }
        }

        // A river kill can happen while enumerating other targets. Capture
        // the route at the moment of the kill and materialize it in Tick.
        private readonly int[] pendingEscort = new int[2];
        internal void QueueEscort(int team) => pendingEscort[team] = 1 + ChooseEscortRoute(team);
        internal void WriteEscortState(System.IO.BinaryWriter w)
        {
            w.Write(pendingEscort[0]);
            w.Write(pendingEscort[1]);
        }

        private void TickField(OfflineSkirmish sim, MatchMotion motion, uint tick)
        {
            if (sim.FieldVariant != 4) return;
            var field = sim.FieldBalance;
            for (int team = 0; team < 2; team++)
            {
                if (pendingEscort[team] == 0) continue;
                int route = pendingEscort[team] - 1;
                pendingEscort[team] = 0;
                var path = routes[route];
                Vector2 spawn = path.TeamAt(team, path.Length * field.escort_progress);
                spawn = motion.MoveOtherBody(spawn, Vector2.Zero, field.escort_body);
                creeps.Add(new Creep(++lastId, team, route, path.lane, spawn, tick, cfg, field, CreepKind.Escort));
            }
            int count = creeps.Count;
            for (int i = 0; i < count; i++)
            {
                var c = creeps[i];
                if (c.Health <= 0f || c.Kind is not (CreepKind.Escort or CreepKind.Companion)) continue;
                if (tick >= c.SummonExpiresAt) { DamageCreep(c, c.Health, match:sim); continue; }
                if (c.Kind != CreepKind.Escort || tick < c.StunnedUntil) continue;
                uint age = tick - (c.SummonExpiresAt - SkillTiming.Ticks(field.escort_life));
                bool pulse = age % SkillTiming.Ticks(field.escort_period) == 0;
                if (!pulse && tick < c.NextAttack) continue;
                if (!sim.AccompanyEscort(c.Team, c.Position, pulse) || tick < c.NextAttack) continue;
                // Escorting requires a living hero nearby. The companion can
                // be killed by the defenders before its single siege strike.
                c.NextAttack = tick + SkillTiming.Ticks(field.satellite_interval);
                creeps.Add(new Creep(++lastId, c.Team, c.Route, c.Lane, c.Position, tick, cfg, field, CreepKind.Companion));
            }
        }

        private void TickEscort(Creep c, OfflineSkirmish sim, MatchMotion motion, uint tick)
        {
            Vector2 destination = routes[c.Route].Forward(c.Team, c.Position);
            int id = NearestBuilding(c.Team, c.Position, cfg.aggro_range, route:c.Route);
            if (id >= 0)
            {
                var building = Objectives.BuildingAt(id);
                // Field escorts help breach a lane. They cannot destroy a core.
                if (building.IsCore) { DamageCreep(c, c.Health, match:sim); return; }
                destination = building.Position;
                if (Edge(c.Position, destination, radii[id]) <= c.AttackRange)
                {
                    if (c.Kind == CreepKind.Escort) return;
                    float actual = Objectives.Hit(id, c.Team, sim.FieldBalance.satellite_strike,
                        true, true, tick, out float shield, directSiege:true);
                    if (actual > 0f) StructureDamaged?.Invoke(new StructureHit(id, tick, -1, c, actual, shield, 0));
                    DamageCreep(c, c.Health, match:sim);
                    return;
                }
            }
            Vector2 delta = destination - c.Position;
            float distance = delta.Length();
            if (distance <= 0f) return;
            c.Facing = delta / distance;
            c.Position = motion.MoveOtherBody(c.Position, c.Facing *
                Math.Min(distance, c.MoveSpeed / MatchMotion.TickRate), c.BodyRadius);
        }
    }
}
