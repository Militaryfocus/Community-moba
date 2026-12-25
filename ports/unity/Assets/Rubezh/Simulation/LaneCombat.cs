using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Offline integration of the lane rules. Data classes map the original JSON keys.
    public sealed class LaneCombat
    {
        [Serializable] public sealed class CreepData
        {
            public bool enabled;
            public int per_wave;
            public float[] lanes = Array.Empty<float>();
            public float first_wave_sec, wave_interval_sec, wave_gap_x, spawn_offset, lane_spawn_frac;
            public float hp_max, late_start_sec, late_per_min_frac, late_max_mult;
            public float move_speed, body_radius, attack_range, attack_damage, attack_cooldown, aggro_range;
        }

        [Serializable] public sealed class DefenseData
        {
            public bool gates;
            public float hp_max, attack_range, attack_damage, attack_cooldown, creep_damage_mult;
            public float vision_range;
            public float fortify_radius, hero_damage_mult_without_creeps, early_guard_sec, early_guard_mult;
            public float hero_ramp_per_hit, hero_ramp_max;
        }

        public sealed class Creep
        {
            public int Id { get; }
            public int Team { get; }
            public Vector2 Facing { get; internal set; }
            public uint AttackTick { get; internal set; }
            public float Lane { get; }
            internal int Route { get; }
            public Vector2 Position { get; internal set; }
            public float Health { get; internal set; }
            public readonly bool Empowered, Banner;
            internal readonly float DamageMultiplier;
            internal uint NextAttack, StunnedUntil;
            internal int LastHitHero = -1;

            internal Creep(int id, LaneObjectives.WaveSpawn spawn, float healthMultiplier = 1f, bool empowered = false, bool banner = false)
            {
                Id = id; Team = spawn.Team; Lane = spawn.Lane; Route = spawn.Route; Position = spawn.Position;
                Facing = Team == 0 ? Vector2.UnitY : -Vector2.UnitY;
                Health = spawn.Health * healthMultiplier; DamageMultiplier = spawn.DamageMultiplier;
                Empowered = empowered; Banner = banner;
            }
        }

        public LaneObjectives Objectives { get; }
        public IReadOnlyList<Creep> Creeps => creeps;
        private readonly CreepData cfg;
        private readonly DefenseData tower, core;
        private readonly float coreZ;
        private readonly ArenaRoute[] routes;
        internal bool HasThreeRoutes => routes.Length == 3;
        private readonly float[] radii;
        private readonly uint[] nextDefense;
        private readonly bool[] towerRewarded;
        private readonly int[] lastHero, repeatedHits;
        private int lastId;
        private readonly List<Creep> creeps = new List<Creep>();
        // Bounded presentation-only lethal hit witness, no allocations or
        // visibility scans in headless matches with presentation disabled.
        private OfflineSkirmish? deathPresentation;
        private int deathTeam=-1;
        private List<(int Id,int Team,uint Tick,Vector2 Point)>? creepDeathCues;
        internal void EnableCreepDeathPresentation(OfflineSkirmish match,int team)
        {
            deathPresentation=match;deathTeam=team;
            if(creepDeathCues==null)creepDeathCues=new List<(int,int,uint,Vector2)>(32);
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
                    !deathPresentation.CanSeePoint(deathTeam,cue.Point,cfg.body_radius))return false;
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
            if (HasThreeRoutes)
            {
                cfg.lanes = Array.ConvertAll(routes, r => r.lane);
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
            radii = new List<float>(bodyRadii).ToArray();
            nextDefense = new uint[buildings.Count];
            towerRewarded = new bool[buildings.Count];
            for (int i = 0; i < buildings.Count; i++)
                towerRewarded[i] = buildings[i].IsCore || buildings[i].Health <= 0f;
            lastHero = new int[buildings.Count];
            repeatedHits = new int[buildings.Count];
            Array.Fill(lastHero, -1);
            Objectives = new LaneObjectives(buildings, tower.gates, tower.hero_damage_mult_without_creeps,
                tower.creep_damage_mult, core.creep_damage_mult, tower.early_guard_sec, tower.early_guard_mult);
        }

        internal int BlessingRouteCount => Math.Max(1, cfg.lanes.Length);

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
                    for (int j = 1; j < cfg.lanes.Length; j++)
                        if (Math.Abs(b.Position.X - cfg.lanes[j]) < Math.Abs(b.Position.X - cfg.lanes[nearest])) nearest = j;
                    if (nearest == route) towers++;
                }
                if (bot && match.Guardian != null && cfg.lanes.Length > 0)
                    for (int j = 0; j < match.PlayerCount; j++)
                    {
                        var p = match.PlayerAt(j);
                        if (p.Alive && p.Hero.Spec.Team != team && match.CanSeeHero(team, j) &&
                            (HasThreeRoutes ? routes[route].DistanceTo(p.Hero.Position) : Math.Abs(p.Hero.Position.X - cfg.lanes[route])) <= match.Guardian.Balance.blessing_bot_lane_radius) seen++;
                    }
                var candidate = (NoTowers: towers == 0, Seen: seen, NegativeTowers: -towers);
                if (candidate.CompareTo(best) < 0) { best = candidate; choice = route; }
            }
            return choice;
        }

        public int? WinnerAtTimeLimit()
        {
            if (Objectives.Winner.HasValue) return Objectives.Winner;
            float left = 0f, right = 0f;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var b = Objectives.BuildingAt(i);
                if (!b.IsCore) continue;
                if (b.Team == 0) left = b.Health / b.MaxHealth;
                else right = b.Health / b.MaxHealth;
            }
            return left > right ? 0 : right > left ? 1 : (int?)null;
        }

        internal float KitCreepRadius => cfg.body_radius;
        internal float KitBuildingRadius(int index) => radii[index];

        internal bool KitHitBuilding(int index, int team, float damage, uint tick)
        {
            var target = Objectives.BuildingAt(index);
            bool waveNearby = false;
            foreach (var c in creeps)
                if (c.Team == team && c.Health > 0f &&
                    Vector2.DistanceSquared(c.Position, target.Position) <= tower.fortify_radius * tower.fortify_radius)
                { waveNearby = true; break; }
            return Objectives.Hit(index, team, damage, false, waveNearby, tick) > 0;
        }

        internal bool TryHeroAttack(MatchMotion.HeroState hero, float range, float damage, uint tick, int finisherIndex = -1, OfflineSkirmish? match = null)
        {
            int creep = NearestCreep(hero.Spec.Team, hero.Position, range, match: match);
            if (creep >= 0)
            {
                DamageCreep(creeps[creep], damage, finisherIndex);
                return true;
            }
            int building = NearestBuilding(hero.Spec.Team, hero.Position, range);
            if (building < 0) return false;
            var target = Objectives.BuildingAt(building);
            bool waveNearby = false;
            foreach (var c in creeps)
                if (c.Team == hero.Spec.Team && c.Health > 0f &&
                    Vector2.DistanceSquared(c.Position, target.Position) <= tower.fortify_radius * tower.fortify_radius)
                { waveNearby = true; break; }
            return Objectives.Hit(building, hero.Spec.Team, damage, false, waveNearby, tick) > 0;
        }

        internal void DamageCreep(Creep target, float damage, int finisherIndex = -1)
        {
            if (target.Health <= 0f || !(damage > 0f) || float.IsInfinity(damage)) return;
            target.Health = Math.Max(0f, target.Health - damage);
            if (target.Health <= 0f)
            {
                target.LastHitHero=finisherIndex;
                if(deathPresentation!=null && creepDeathCues!=null && (target.Team==deathTeam || !deathPresentation.UsesTeamVision ||
                    deathPresentation.CanSeePoint(deathTeam,target.Position,cfg.body_radius)))
                {
                    if(creepDeathCues.Count>=256)creepDeathCues.RemoveAt(0);
                    creepDeathCues.Add((target.Id,target.Team,deathPresentation.TickIndex,target.Position));
                }
            }
        }

        internal void HitCreepsWithDash(int team, Vector2 position, float radius, float damage, uint stunnedUntil, int finisherIndex = -1)
        {
            foreach (var target in creeps)
            {
                if (target.Health <= 0f || target.Team == team || Edge(position, target.Position, cfg.body_radius) > radius)
                    continue;
                DamageCreep(target, damage, finisherIndex);
                if (target.Health > 0f) target.StunnedUntil = Math.Max(target.StunnedUntil, stunnedUntil);
            }
        }

        internal float AssignedRoute(float slot) => routes[slot < 0f ? 0 : slot > 0f ? 2 : 1].lane;
        internal float PositionRoleRoute(ArenaRole role) => routes[ArenaRoles.Route(role)].lane;
        internal Vector2 Approach(MatchMotion.HeroState hero) =>
            HasThreeRoutes ? routes[ArenaRoute.FromLane(routes, AssignedRoute(hero.Spec.Slot))].Forward(hero.Spec.Team, hero.Position)-hero.Position :
            Goal(hero.Spec.Team, hero.Position, Math.Sign(hero.Position.X)) - hero.Position;
        internal Vector2 RouteApproach(int team, Vector2 from, float lane, bool opening)
        {
            var route = routes[ArenaRoute.FromLane(routes, lane)];
            return route.Forward(team, from, opening ? .32f : 1f) - from;
        }

        internal bool BotWaitForFirstWave(int team, float lane, float stagingDepth, uint tick)
        {
            // Never stall if the first wave is intercepted or the map has no waves.
            if (!cfg.enabled || cfg.per_wave <= 0 || cfg.wave_interval_sec <= 0f ||
                tick >= SkillTiming.Ticks(cfg.first_wave_sec + cfg.wave_interval_sec)) return false;
            int route = -1;
            for (int i = 0; i < cfg.lanes.Length; i++)
                if (Math.Abs(cfg.lanes[i] - lane) < .01f) { route = i; break; }
            if (route < 0) return false;
            float side = team == 0 ? -1f : 1f;
            foreach (var creep in creeps)
                if (creep.Team == team && creep.Health > 0f && creep.Route == route &&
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
                if (d >= best || !BotHasTowerCover(team, towerTarget.Position, towerReach)) continue;
                index = i;
                best = d;
            }
            return index >= 0;
        }

        internal bool TryBotWaveHit(MatchMotion.HeroState actor, int index, float range, float damage, uint tick, float towerReach)
        {
            var b = Objectives.BuildingAt(index);
            if (b.IsCore || b.Team == actor.Spec.Team || b.Health <= 0f ||
                Edge(actor.Position, b.Position, radii[index]) > range || !BotHasTowerCover(actor.Spec.Team, b.Position, towerReach))
                return false;
            return KitHitBuilding(index, actor.Spec.Team, damage, tick);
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

        private bool BotHasTowerCover(int team, Vector2 at, float reach)
        {
            float limit = reach * reach;
            foreach (var c in creeps)
                if (c.Team == team && c.Health > 0f && Vector2.DistanceSquared(c.Position, at) <= limit)
                    return true;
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
                if (!BotHasTowerCover(team, t.Position, reach)) return true;
            }
            return false;
        }

        internal Vector2 BotRespectTowers(int team, Vector2 from, Vector2 move, float reach, float lowHealth)
        {
            var step = move.LengthSquared() >= .000001f ? Vector2.Normalize(move) * .6f : Vector2.Zero;
            float check = reach + .6f, escape = reach + .3f;
            for (int i = 0; i < Objectives.BuildingCount; i++)
            {
                var t = Objectives.BuildingAt(i);
                if (t.Team == team || t.IsCore || t.Health <= 0f ||
                    Vector2.DistanceSquared(from + step, t.Position) > check * check ||
                    PublicStructureHealthFraction(i)<lowHealth ||
                    BotHasTowerCover(team, t.Position, reach)) continue;
                var away = from - t.Position;
                return away.LengthSquared() < escape * escape ? away : Vector2.Zero;
            }
            return move;
        }

        internal void Tick(OfflineSkirmish sim, MatchMotion motion)
        {
            uint tick = sim.TickIndex;
            if (cfg.enabled && LaneObjectives.IsWaveTick(tick, cfg.first_wave_sec, cfg.wave_interval_sec))
            {
                LaneObjectives.FillWave(wave, cfg.lanes, cfg.per_wave, cfg.wave_gap_x, cfg.spawn_offset,
                    cfg.lane_spawn_frac, coreZ, motion.HalfExtent, motion.Margin, cfg.hp_max, tick,
                    cfg.late_start_sec, cfg.late_per_min_frac, cfg.late_max_mult);
                if (HasThreeRoutes)
                {
                    // Preserve authored wave timing, health and multiplicity.
                    // Spawn offsets are taken along each path, not across the base.
                    for (int i = 0; i < wave.Count; i++)
                    {
                        var w = wave[i];
                        float lead = 3.2f + (cfg.per_wave-1-w.Slot)*cfg.wave_gap_x;
                        var r = routes[w.Route];
                        wave[i] = new LaneObjectives.WaveSpawn(w.Team, r.lane, r.TeamAt(w.Team,lead),
                            w.Health, w.DamageMultiplier, w.Route, w.Slot);
                    }
                }
                int route0 = -1, route1 = -1;
                bool banner0 = false, banner1 = false;
                var guardian = sim.Guardian;
                if (wave.Count > 0 && guardian != null)
                {
                    if (!guardian.ConsumeWave(0, out route0, out banner0)) route0 = -1;
                    if (!guardian.ConsumeWave(1, out route1, out banner1)) route1 = -1;
                }
                foreach (var spawn in wave)
                {
                    bool empowered = spawn.Route == (spawn.Team == 0 ? route0 : route1);
                    bool banner = empowered && (spawn.Team == 0 ? banner0 : banner1) && spawn.Slot == cfg.per_wave - 1;
                    float mult = empowered && guardian != null ? guardian.Balance.blessing_creep_hp_mult *
                        (banner ? guardian.Balance.blessing_banner_hp_mult : 1f) : 1f;
                    creeps.Add(new Creep(++lastId, spawn, mult, empowered, banner));
                }
            }

            activeBanners.Clear();
            if (sim.Guardian != null)
                foreach (var c in creeps)
                    if (c.Banner && c.Health > 0) activeBanners.Add(c);
            foreach (var c in creeps)
            {
                if (c.Health <= 0f || tick < c.StunnedUntil || Objectives.Winner.HasValue) continue;
                int ci = NearestCreep(c.Team, c.Position, cfg.aggro_range, HasThreeRoutes ? c.Route : -1);
                int hi = NearestHero(sim, c.Team, c.Position, cfg.aggro_range, HasThreeRoutes ? 0f : c.Lane);
                int bi = NearestBuilding(c.Team, c.Position, cfg.aggro_range, HasThreeRoutes ? 0f : c.Lane, route: HasThreeRoutes ? c.Route : -1);
                float best = float.PositiveInfinity;
                var dest = HasThreeRoutes ? routes[c.Route].Forward(c.Team, c.Position) : Goal(c.Team, c.Position, c.Lane);
                if (ci >= 0)
                {
                    dest = creeps[ci].Position;
                    best = Edge(c.Position, dest, cfg.body_radius);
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

                if (best <= cfg.attack_range)
                {
                    if (tick < c.NextAttack) continue;
                    var blessing = sim.Guardian?.Balance;
                    float amount = cfg.attack_damage * c.DamageMultiplier;
                    if (c.Empowered && blessing != null)
                    {
                        amount *= blessing.blessing_creep_damage_mult;
                        if (bi >= 0 && !Objectives.BuildingAt(bi).IsCore) amount *= blessing.blessing_tower_damage_mult;
                    }
                    if (ci >= 0) DamageCreep(creeps[ci], amount);
                    else if (hi >= 0) sim.ApplyLaneDamage(hi, amount, c.Team);
                    else if (bi >= 0) Objectives.Hit(bi, c.Team, amount, true, true, tick);
                    var aim = dest - c.Position;
                    if (aim.LengthSquared() > 0.000001f) c.Facing = Vector2.Normalize(aim);
                    c.AttackTick = tick;
                    float speed = 1f;
                    if (blessing != null && blessing.blessing_banner_speed_mult > 1f)
                        foreach (var banner in activeBanners)
                            if (banner.Health > 0f && banner.Team == c.Team && banner.Id != c.Id &&
                                Vector2.DistanceSquared(banner.Position, c.Position) <= blessing.blessing_banner_radius * blessing.blessing_banner_radius)
                            { speed = blessing.blessing_banner_speed_mult; break; }
                    c.NextAttack = tick + Delay(cfg.attack_cooldown / speed);
                    continue;
                }
                var delta = dest - c.Position;
                float distance = delta.Length();
                float step = cfg.move_speed / MatchMotion.TickRate;
                if (distance > 0f)
                {
                    var next = motion.MoveOtherBody(c.Position, delta * (Math.Min(step, distance) / distance), cfg.body_radius);
                    Vector2 traveled = next - c.Position;
                    if (traveled.LengthSquared() > 0.000001f) c.Facing = Vector2.Normalize(traveled);
                    c.Position = next;
                }
            }

            for (int i = 0; i < Objectives.BuildingCount && !Objectives.Winner.HasValue; i++)
            {
                var b = Objectives.BuildingAt(i);
                if (b.Health <= 0 || tick < nextDefense[i]) continue;
                var d = b.IsCore ? core : tower;
                int ci = NearestCreep(b.Team, b.Position, d.attack_range);
                int hi = ci < 0 ? NearestHero(sim, b.Team, b.Position, d.attack_range) : -1;
                if (ci >= 0)
                {
                    DamageCreep(creeps[ci], d.attack_damage);
                    lastHero[i] = -1;
                }
                else if (hi >= 0)
                {
                    repeatedHits[i] = lastHero[i] == hi ? repeatedHits[i] + 1 : 0;
                    lastHero[i] = hi;
                    float mult = b.IsCore ? 1f : Math.Min(tower.hero_ramp_max, 1f + repeatedHits[i] * tower.hero_ramp_per_hit);
                    sim.ApplyLaneDamage(hi, d.attack_damage * mult, b.Team);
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
                if (c.Health <= 0f) sim.CreditEconomyCreep(c.Team, c.Position, c.LastHitHero);
            creeps.RemoveAll(c => c.Health <= 0f);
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
                if (c.Team == team || c.Health <= 0f || (route >= 0 && c.Route != route)) continue;
                float dist = Edge(position, c.Position, cfg.body_radius);
                if ((dist < range || (found < 0 && dist == range)) &&
                    (match?.UsesTeamVision != true || match.CanSeePoint(team, c.Position, cfg.body_radius)))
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

        private int NearestHero(OfflineSkirmish sim, int team, Vector2 position, float range, float lane = 0f)
        {
            int found = -1;
            for (int i = 0; i < sim.PlayerCount; i++)
            {
                var p = sim.PlayerAt(i);
                if (!p.Alive || p.Hero.Spec.Team == team || !sim.CanSeeHero(team, i) ||
                    (lane != 0f && Math.Sign(p.Hero.Position.X) != lane)) continue;
                float dist = Edge(position, p.Hero.Position, p.Hero.Spec.BodyRadius);
                if (dist < range || (found < 0 && dist == range)) { found = i; range = dist; }
            }
            return found;
        }

        private static float Edge(Vector2 from, Vector2 to, float radius) =>
            Math.Max(0f, Vector2.Distance(from, to) - radius);
        private static uint Delay(float seconds) => (uint)Math.Max(1f, MathF.Ceiling(seconds * MatchMotion.TickRate));
    }
}
