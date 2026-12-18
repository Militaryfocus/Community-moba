#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        [Serializable] internal sealed class EscortRules
        {
            public bool enabled = false;
            public int escort_bots = 0;
            public float min_hp_frac = 0f, join_distance = 0f, defend_radius_pad = 0f, tower_wave_distance = 0f;
            public float follow_ahead = 0f, banner_follow_ahead = 0f, slot_spacing = 0f, arrival_radius = 0f, siege_reach_inset = 0f;
        }

        private EscortRules? escortRules;
        private bool reserveEscortDefense, escortActiveSiegeOnly;
        private int[] escortSeats = Array.Empty<int>();
        private readonly int[] escortRoutes = new int[2];
        private readonly int[] escortTowers = new int[2];
        private readonly int[] baseGuards = new int[2];
        private readonly Vector2[] guardPositions = new Vector2[2];
        private readonly LaneCombat.Creep?[] escortWaves = new LaneCombat.Creep?[2];

        private void ConfigureBlessedEscort(EscortRules? config, bool reserveDefense, bool activeSiegeOnly)
        {
            if (config is not { enabled: true }) return;
            if (config.escort_bots is < 1 or > 3 || config.min_hp_frac is <= 0f or > 1f ||
                config.join_distance <= 0f || config.tower_wave_distance <= 0f ||
                config.slot_spacing < 0f || config.arrival_radius <= 0f ||
                config.follow_ahead < 0f || config.banner_follow_ahead < 0f ||
                config.defend_radius_pad < 0f || config.siege_reach_inset < 0f)
                throw new ArgumentException("Invalid blessed escort rules.", nameof(config));
            escortRules = config;
            reserveEscortDefense = reserveDefense;
            escortActiveSiegeOnly = activeSiegeOnly;
            escortSeats = new int[hp.Length];
        }

        private bool EscortEligible(int i, int team, EscortRules config) =>
            UsesTactics(i) && motion.HeroAt(i).Spec.Team == team &&
            hp[i] / MaxHealth(i) >= Math.Max(config.min_hp_frac, tactics!.return_hp_frac) &&
            TickIndex + 1 >= blockActionUntil[i] && recall?.Active(i) != true && KitTaunter(i, TickIndex + 1) < 0;

        private void PrepareBlessedFormation()
        {
            if (escortRules is not { } cfg || Lanes is not { } lanes || Guardian is not { } guardian) return;
            Array.Fill(escortSeats, -1);
            for (int team = 0; team < 2; team++)
            {
                baseGuards[team] = -1;
                int route = guardian.Reward(team).Route;
                escortRoutes[team] = route;
                escortTowers[team] = -1;
                var lead = lanes.BlessedAnchor(team, route);
                escortWaves[team] = lead;
                int tower = lead == null ? -1 : lanes.BlessedSiegeTower(team, route);
                bool canEscort = tower >= 0 && (!escortActiveSiegeOnly || lead!.Banner ||
                    lanes.HasBlessedCover(team, route, lanes.Objectives.BuildingAt(tower).Position, cfg.tower_wave_distance));
                if (!canEscort && lanes.BlessedAnchor(1 - team, guardian.Reward(1 - team).Route) == null) continue;

                var threatened = ThreatenedDefense(team, route, cfg, canEscort);
                if (threatened >= 0)
                {
                    var b = lanes.Objectives.BuildingAt(threatened);
                    guardPositions[team] = b.Position;
                    baseGuards[team] = ClosestEscort(team, b.Position, cfg, -1, b.IsCore ? float.PositiveInfinity : cfg.join_distance);
                    // An attack on the Core cancels every escort seat, even if no guard is available.
                    if (b.IsCore || (reserveEscortDefense && baseGuards[team] < 0)) continue;
                }

                if (!canEscort || lead == null) continue;
                if (reserveEscortDefense && !escortActiveSiegeOnly && threatened < 0)
                {
                    int post = ReserveDefensePost(team, route);
                    if (post >= 0)
                    {
                        var b = lanes.Objectives.BuildingAt(post);
                        float facing = team == 0 ? 1f : -1f;
                        guardPositions[team] = b.Position + new Vector2(0f, facing * lanes.KitBuildingRadius(post));
                        baseGuards[team] = ClosestEscort(team, guardPositions[team], cfg, -1, cfg.join_distance);
                        if (baseGuards[team] < 0) continue;
                    }
                }
                escortTowers[team] = tower;
                int seats = reserveEscortDefense ? Math.Min(2, cfg.escort_bots) : cfg.escort_bots;
                for (int rank = 0; rank < seats; rank++)
                {
                    float join = escortActiveSiegeOnly ? Math.Min(cfg.join_distance, cfg.tower_wave_distance + tactics!.lane_width) : cfg.join_distance;
                    int next = ClosestEscort(team, lead.Position, cfg, baseGuards[team], join);
                    if (next < 0) break;
                    escortSeats[next] = rank;
                }
            }
        }

        private int ClosestEscort(int team, Vector2 at, EscortRules cfg, int exclude, float reach)
        {
            int best = -1;
            float distance = reach * reach;
            for (int i = 0; i < hp.Length; i++)
            {
                if (i == exclude || escortSeats[i] >= 0 || !EscortEligible(i, team, cfg)) continue;
                var actor = motion.HeroAt(i);
                float d = Vector2.DistanceSquared(actor.Position, at);
                if (d > distance || (d == distance && best >= 0 &&
                    actor.Spec.Id >= motion.HeroAt(best).Spec.Id)) continue;
                best = i;
                distance = d;
            }
            return best;
        }

        private int ReserveDefensePost(int team, int escortRoute)
        {
            var lanes = Lanes!;
            int best = -1;
            float depth = float.NegativeInfinity;
            for (int i = 0; i < lanes.Objectives.BuildingCount; i++)
            {
                var b = lanes.Objectives.BuildingAt(i);
                if (b.Team != team || b.IsCore || b.Health <= 0f || lanes.Objectives.IsProtected(i) ||
                    Math.Sign(b.Position.X) == Math.Sign(lanes.RouteX(escortRoute))) continue;
                float score = b.Position.Y * (team == 0 ? 1f : -1f);
                if (score > depth) { depth = score; best = i; }
            }
            return best;
        }

        private int ThreatenedDefense(int team, int escortRoute, EscortRules cfg, bool escorting)
        {
            var lanes = Lanes!;
            int best = -1;
            float depth = float.NegativeInfinity;
            float near = tactics!.tower_range + cfg.defend_radius_pad;
            for (int i = 0; i < lanes.Objectives.BuildingCount; i++)
            {
                var b = lanes.Objectives.BuildingAt(i);
                if (b.Team != team || b.Health <= 0f) continue;
                bool pressure = false;
                bool offLane = Math.Sign(b.Position.X) != Math.Sign(lanes.RouteX(escortRoute));
                if (b.IsCore || (escorting && offLane))
                    for (int j = 0; j < hp.Length; j++)
                        if (hp[j] > 0f && motion.HeroAt(j).Spec.Team != team && CanSeeHero(team, j) &&
                            Vector2.DistanceSquared(motion.HeroAt(j).Position, b.Position) <= near * near)
                        { pressure = true; break; }
                if (!pressure)
                    foreach (var creep in lanes.Creeps)
                        if (creep.Team != team && creep.Health > 0f &&
                            (creep.Empowered || (reserveEscortDefense && escorting && offLane)) &&
                            Vector2.DistanceSquared(creep.Position, b.Position) <= near * near)
                        { pressure = true; break; }
                if (!pressure) continue;
                if (b.IsCore) return i;
                float candidate = b.Position.LengthSquared();
                if (candidate > depth) { depth = candidate; best = i; }
            }
            return best;
        }

        private bool TryBlessedFormationMove(int i, MatchMotion.HeroState actor, int enemy, float enemyDistance,
            TacticsRules rules, out Vector2 move)
        {
            move = Vector2.Zero;
            if (escortRules is not { } cfg || Lanes is not { } lanes || Guardian == null) return false;
            int team = actor.Spec.Team;
            if (baseGuards[team] == i)
            {
                intentions[i] = BotIntent.GuardBase;
                if (enemy < 0 || enemyDistance > attacks[i].Range)
                    move = SafeApproach(actor, StopNear(actor.Position, guardPositions[team], cfg.arrival_radius + actor.Spec.BodyRadius), rules);
                return true;
            }
            int rank = escortSeats[i], index = escortTowers[team];
            if (rank < 0 || index < 0 || escortWaves[team] is not { } wave) return false;

            // Do not leave an enemy in immediate attack range to follow a creep.
            if (enemy >= 0 && enemyDistance <= attacks[i].Range)
            {
                intentions[i] = BotIntent.Fight;
                return true;
            }
            float forward = team == 0 ? 1f : -1f;
            var b = lanes.Objectives.BuildingAt(index);
            float offset = (rank - (cfg.escort_bots - 1) * .5f) * cfg.slot_spacing;
            var goal = wave.Position + new Vector2(offset, forward * (wave.Banner ? cfg.banner_follow_ahead : cfg.follow_ahead));
            intentions[i] = BotIntent.Escort;
            if (lanes.HasBlessedCover(team, escortRoutes[team], b.Position, cfg.tower_wave_distance))
            {
                float hit = attacks[i].Range, radius = lanes.KitBuildingRadius(index);
                float stand = radius + Math.Max(hit * .5f, hit - cfg.siege_reach_inset - cfg.arrival_radius);
                var behind = Vector2.Normalize(new Vector2(offset, -forward * stand));
                goal = b.Position + behind * stand;
                intentions[i] = BotIntent.BlessedSiege;
                siegeTargets[i] = index;
            }
            move = SafeApproach(actor, StopNear(actor.Position, goal, cfg.arrival_radius), rules);
            return true;
        }

        internal (int escorts, int guard) BlessedFormationAt(int team)
        {
            if (escortRules == null) return (0, -1);
            int count = 0;
            for (int i = 0; i < hp.Length; i++)
                if (escortSeats[i] >= 0 && motion.HeroAt(i).Spec.Team == team) count++;
            return (count, baseGuards[team]);
        }
    }
}
