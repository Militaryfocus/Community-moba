#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal enum BotIntent { Lane, Fight, Retreat, River, Camp, Guardian, Siege, Opening, Escort, Ambush, Signal, Defend }

        [Serializable] internal sealed class TacticsRules
        {
            public float engage_range = 0f, retreat_hp_frac = 0f, return_hp_frac = 0f, fountain_stop_dist = 0f;
            public float objective_foe_dist = 0f, objective_min_hp_frac = 0f, approach_margin = 0f;
            public float lane_x = 0f, lane_join_dist = 0f, lane_width = 0f, lair_margin = 0f;
            public float off_lane_penalty = 0f, tower_range = 0f, tower_low_hp_frac = 0f, defend_dist = 0f;
            public float opening_staging_z = 0f, unity_opening_engage_range = 0f;
            public float focus_hp_weight = 0f, focus_reach_bonus = 0f, dive_finish_hp_frac = 0f;
            public float preferred_dist_frac = 0f, too_close_frac = 0f;
            public float camp_detour_dist = 0f, camp_min_hp_frac = 0f, strazh_foe_clear_dist = 0f;
            public int strazh_min_allies = 0, strazh_min_lead = 0;
            public string[] camp_roles = Array.Empty<string>();
            public bool map_tactical_roles=false,map_alternate_combat_order=false,map_alternate_creep_order=false;
            public float tower_disengage_hp_frac=0f;
            public float tactical_group_radius=0f,tank_group_retreat_frac=0f,tank_group_return_frac=0f,
                outnumbered_health_frac=0f,support_kite_range=0f,roam_escort_radius=0f,
                ambush_seek_radius=0f,ambush_target_radius=0f;
            public int outnumbered_margin=0;
            public float signal_help_radius=0f,signal_retreat_radius=0f,signal_response_min_hp=0f;
            public int signal_help_limit=0;
            public BotModel? self_play = null, self_play_combat = null, self_play_trial_2000 = null;
            public float pursuit_span = 0f, retreat_span = 0f, objective_span = 0f, spacing_span = 0f;
            public bool team_plans=false,team_guard_gold=false;
            public int exp_margin_ticks=60, mid_rotation_ticks=150, camp_memory_ticks=180, roam_extension_ticks=90;
            public int chase_limit_ticks=90;
            public int hold_wave_ticks=90,hold_wave_cooldown=5400,hold_wave_min=90,hold_wave_max=300;
            public int ward_wait_ticks=90,ward_delay_ticks=45,transfer_ticks=90,split_ticks=150;
            public float ward_hold_radius=4f,transfer_radius=3f;
            public bool chase_limit_trial=false, rally_vote_trial=false;
            public int rally_duration_ticks=240, rally_cooldown_ticks=90, rally_warning_ticks=60, rally_vote_ticks=90;
            public float rally_warning_radius=5f;
            public int team_step_ticks=0,team_hold_ticks=0,team_ambush_ticks=0,team_fallback_ticks=0;
            public float team_focus_radius=0f,team_peel_radius=0f,team_follow_weight=0f,team_peel_weight=0f,team_reserve_sec=0f;
        }

        private TacticsRules? tactics;
        private bool portLaneCare, portDefenseFocus, portWaveSiege, releaseEarlyRiverRally;
        private float tacticalEngageRange;
        private int[] blueOrder=Array.Empty<int>(),redOrder=Array.Empty<int>();
        internal bool AlternateMapCombat=>Lanes?.HasThreeRoutes==true&&tactics?.map_alternate_combat_order==true&&blueOrder.Length==hp.Length;
        private uint combatOrderSalt;
        private bool invertInitiative; // Explicit offline counterfactual, never inferred from the roster.
        internal bool AlternateMapCreepOrder=>AlternateMapCombat&&tactics?.map_alternate_creep_order==true;
        internal bool RedFirst
        {
            get
            {
                if(!AlternateMapCombat)return false;
                uint tick=unchecked(TickIndex+combatOrderSalt*37u);
                return (((tick^(tick>>3)^(tick>>5))&1u)!=0) ^ invertInitiative;
            }
        }
        internal uint NavigationStalls(int index) => motion.BlockedTicks(index);
        private int CombatActor(int index)=>AlternateMapCombat?(RedFirst?redOrder[index]:blueOrder[index]):index;
        private ArenaRole[] mapRoles = Array.Empty<ArenaRole>();
        private uint roleOpeningTicks, roamMidTicks;
        private float roamFollow;

        public void ConfigureMapRoles(float openingSeconds, float roamMidSeconds, float roamFollowDistance, BattlePlan plan = default)
        {
            if (TickIndex != 0 || Lanes?.HasThreeRoutes != true || economyRoles == null)
                throw new InvalidOperationException("Set up three-lane roles after economy and before the first tick.");
            if (!(openingSeconds > 0f) || !(roamMidSeconds > 0f) || roamMidSeconds > openingSeconds ||
                !(roamFollowDistance > 0f) || float.IsInfinity(openingSeconds) || float.IsInfinity(roamFollowDistance))
                throw new ArgumentException("Invalid role opening parameters.");
            var assigned = new ArenaRole[hp.Length];
            var seen = new bool[2, 5];
            for (int i = 0; i < assigned.Length; i++)
            {
                var team = motion.HeroAt(i).Spec.Team;
                var role = ArenaRoles.ForClass(economyRoles[i]);
                if (seen[team, (int)role]) throw new ArgumentException("Duplicate role on a team.");
                seen[team, (int)role] = true;
                assigned[i] = role;
            }
            if(mapRoles.Length!=0)throw new InvalidOperationException("Positions are already locked.");
            if(plan.Position>0)
            {
                int team=motion.HeroAt(humanIndex).Spec.Team;
                for(int seat=0;seat<assigned.Length;seat++)
                    if(motion.HeroAt(seat).Spec.Team==team && (int)assigned[seat]+1==plan.Position)
                    {
                        (assigned[humanIndex],assigned[seat])=(assigned[seat],assigned[humanIndex]);
                        break;
                    }
            }
            ConfigurePlans(assigned,plan);
            mapRoles = assigned;
            for(int i=0;i<assigned.Length;i++)Economy!.AssignMapRole(i,assigned[i]);
            ConfigureRoleIncome();
            roleOpeningTicks = SecondsToTicks(openingSeconds);
            roamMidTicks = SecondsToTicks(roamMidSeconds);
            roamFollow = roamFollowDistance;
        }

        public ArenaRole? PositionRole(int index) => mapRoles.Length > index && index >= 0 ? mapRoles[index] : null;

        private int AllyAtRole(int index, int team, ArenaRole role)
        {
            for (int j = 0; j < mapRoles.Length; j++)
                if (j != index && mapRoles[j] == role && hp[j] > 0f && motion.HeroAt(j).Spec.Team == team)
                    return j;
            return -1;
        }

        // A camp location is map knowledge. Its actual position, existence
        // and return phase are not known until the team has vision.
        internal bool TryKnownCamp(int team, NeutralObjectives.Monster camp, out Vector2 position,
            out NeutralObjectives.Monster? target)
        {
            target = null;
            position = camp.Home;
            if(TickIndex<camp.InitialSpawnAt)return true; // public initial timer, not hidden respawn knowledge
            int index=-1;
            if(TeamPlay&&Neutrals!=null)
            {
                for(int n=0;n<Neutrals.Monsters.Count;n++)if(ReferenceEquals(Neutrals.Monsters[n],camp)){index=n;break;}
                if(emptyThrough.GetLength(1)!=Neutrals.Monsters.Count)emptyThrough=new uint[2,Neutrals.Monsters.Count];
            }
            if (!UsesTeamVision || (camp.Alive && CanSeePoint(team, camp.Position, camp.Radius)))
            {
                if(index>=0)emptyThrough[team,index]=0;
                if (!camp.Alive || camp.Phase == NeutralObjectives.CampPhase.Return) return false;
                position = camp.Position;
                target = camp;
                return true;
            }
            if(CanSeePoint(team,camp.Home,camp.Radius))
            {
                if(index>=0)emptyThrough[team,index]=TickIndex+(uint)tactics!.camp_memory_ticks;
                return false;
            }
            return index<0||TickIndex>=emptyThrough[team,index];
        }

        private (Vector2 Position, float Radius, NeutralObjectives.Monster? Target)? OwnJungleCamp(int team, Vector2 from)
        {
            if (Neutrals == null) return null;
            (Vector2 Position, float Radius, NeutralObjectives.Monster? Target)? nearest = null;
            float best = float.PositiveInfinity;
            foreach (var camp in Neutrals.Monsters)
            {
                if (Vector2.Dot(camp.Home, recallData?.Fountain(team) ?? EconomyCore(team)) <= 0f ||
                    !TryKnownCamp(team, camp, out var position, out var target)) continue;
                float distance = Vector2.DistanceSquared(from, position);
                if (distance >= best) continue;
                nearest = (position, camp.Radius, target); best = distance;
            }
            return nearest;
        }
        private bool[] openingReleased = Array.Empty<bool>();
        private int[] lastThreat = Array.Empty<int>();
        private uint[] breakUntil = Array.Empty<uint>();
        private int[] siegeTargets = Array.Empty<int>();
        private bool[] recovering = Array.Empty<bool>();
        private BotIntent[] intentions = Array.Empty<BotIntent>();
        private NeutralObjectives.Monster?[] objectiveTargets = Array.Empty<NeutralObjectives.Monster?>();

        internal void ConfigureBotTactics(TacticsRules rules, bool laneCare = false, bool defenseFocus = false, bool waveSiege = false, bool keepMovingBeforeRiverSpawn = false, bool firstWaveOpening = false, bool reverseInitiative = false)
        {
            if (TickIndex != 0) throw new InvalidOperationException("Set up bot tactics before the first tick.");
            if (!(rules.engage_range > 0f && rules.retreat_hp_frac > 0f &&
                rules.return_hp_frac > rules.retreat_hp_frac && rules.return_hp_frac <= 1f && rules.fountain_stop_dist > 0f))
                throw new ArgumentException("Invalid Godot bot tactics rules.", nameof(rules));
            ValidateTeamRules(rules);
            if (!(rules.too_close_frac >= 0f && rules.preferred_dist_frac >= rules.too_close_frac &&
                rules.preferred_dist_frac <= 1f))
                throw new ArgumentException("Invalid ranged spacing.", nameof(rules));
            if (!(rules.pursuit_span >= 0f && rules.pursuit_span <= .5f &&
                rules.retreat_span >= 0f && rules.retreat_span <= .2f &&
                rules.objective_span >= 0f && rules.objective_span <= .25f &&
                rules.spacing_span >= 0f && rules.spacing_span <= .3f))
                throw new ArgumentException("Invalid self-play bounds.", nameof(rules));
            tactics = rules;
            blueModel = redModel = null;
            BotMix = 0;
            squadMask = 0;
            invertInitiative = reverseInitiative;
            if(rules.map_alternate_combat_order&&Lanes?.HasThreeRoutes==true)
            {
                var blue=new System.Collections.Generic.List<int>(MatchMotion.TeamSize);
                var red=new System.Collections.Generic.List<int>(MatchMotion.TeamSize);
                for(int i=0;i<PlayerCount;i++)(motion.HeroAt(i).Spec.Team==0?blue:red).Add(i);
                blueOrder=new int[PlayerCount];redOrder=new int[PlayerCount];
                blue.CopyTo(blueOrder,0);red.CopyTo(blueOrder,blue.Count);
                red.CopyTo(redOrder,0);blue.CopyTo(redOrder,red.Count);
            }
            portLaneCare = laneCare && rules.lane_x > 0f && rules.tower_range > 0f;
            portDefenseFocus = defenseFocus && rules.defend_dist > 0f;
            portWaveSiege = waveSiege && portLaneCare;
            releaseEarlyRiverRally = keepMovingBeforeRiverSpawn;
            openingReleased = firstWaveOpening && portLaneCare && rules.opening_staging_z > 0f && Lanes != null
                ? new bool[hp.Length] : Array.Empty<bool>();
            // Keep the original Godot profile and older bench profiles untouched.
            tacticalEngageRange = openingReleased.Length > 0 && rules.unity_opening_engage_range > 0f
                ? rules.unity_opening_engage_range : rules.engage_range;
            lastThreat = new int[hp.Length];
            breakUntil = new uint[hp.Length];
            siegeTargets = new int[hp.Length];
            recovering = new bool[hp.Length];
            intentions = new BotIntent[hp.Length];
            objectiveTargets = new NeutralObjectives.Monster?[hp.Length];
            if (rules.team_plans)
            {
                retreatUntil = new uint[hp.Length];
                follow = new FollowUp[hp.Length];
            }
        }

        internal BotIntent Intent(int index) => intentions.Length > index ? intentions[index] : BotIntent.Lane;
        private bool UsesTactics(int i) => tactics != null && !IsControlled(i);

        private (int Allies,int VisibleEnemies) LocalTacticalCounts(int index,float radius) =>
            TacticalCountsAt(index, motion.HeroAt(index).Position, radius);

        private (int Allies,int VisibleEnemies) TacticalCountsAt(int index,Vector2 point,float radius)
        {
            var actor=motion.HeroAt(index);int allies=1,enemies=0;
            float square=radius*radius;
            for(int j=0;j<PlayerCount;j++)
            {
                if(j==index||hp[j]<=0f)continue;
                var other=motion.HeroAt(j);
                if(Vector2.DistanceSquared(point,other.Position)>square)continue;
                if(other.Spec.Team==actor.Spec.Team)allies++;
                else if(CanSeeHero(actor.Spec.Team,j))enemies++;
            }
            return(allies,enemies);
        }
        private int EscortAnchor(int i,TacticsRules rules)
        {
            var actor=motion.HeroAt(i);int selected=-1;float best=float.PositiveInfinity;
            for(int j=0;j<PlayerCount;j++)
            {
                if(j==i||hp[j]<=0f||motion.HeroAt(j).Spec.Team!=actor.Spec.Team||
                    recovering[j]||AtFountain(j)||PositionRole(j)==ArenaRole.Roam)continue;
                var other=motion.HeroAt(j);float d=Vector2.Distance(actor.Position,other.Position);
                if(d>rules.roam_escort_radius)continue;
                float score=d;
                if(PositionRole(j) is ArenaRole.Gold or ArenaRole.Mid)score-=2f;
                if(LocalTacticalCounts(j,rules.tactical_group_radius).VisibleEnemies>0)score-=3f;
                score-=2f*(1f-hp[j]/MaxHealth(j));
                if(score>=best)continue;best=score;selected=j;
            }
            return selected;
        }
        // Do not pull a jungler off an engaged camp for a distant push.
        private bool AvailableToCover(int i)
        {
            if (PositionRole(i) == ArenaRole.Roam || TickIndex >= roleOpeningTicks) return true;
            if (!TeamPlay || TickIndex <= roamMidTicks || Neutrals == null ||
                hp[i] / MaxHealth(i) < tactics!.outnumbered_health_frac) return false;
            var actor = motion.HeroAt(i);
            for (int n = 0; n < Neutrals.Monsters.Count; n++)
            {
                var camp = Neutrals.Monsters[n];
                if (camp.TargetId == actor.Spec.Id &&
                    (camp.Phase is NeutralObjectives.CampPhase.Chase or NeutralObjectives.CampPhase.Windup) &&
                    CanSeePoint(actor.Spec.Team, camp.Position, camp.Radius)) return false;
            }
            return true;
        }

        // A rotation can only respond to a visible push. One nearby
        // defender is enough, with the roamer winning equal travel times.
        internal bool TryGuardLane(int i,TacticsRules rules,out Vector2 intercept)
        {
            intercept=default;
            var role=PositionRole(i);
            if(!UsesTeamVision || Lanes is not {HasThreeRoutes:true} ||
               role is not (ArenaRole.Jungle or ArenaRole.Roam) || rules.defend_dist<=0f ||
               !AvailableToCover(i))return false;
            var actor=motion.HeroAt(i);
            int team=actor.Spec.Team;
            float best=rules.defend_dist*rules.defend_dist;
            float close=rules.tactical_group_radius;
            bool found=false;
            for(int j=0;j<Lanes.Objectives.BuildingCount;j++)
            {
                var tower=Lanes.Objectives.BuildingAt(j);
                if(tower.Team!=team || tower.Health<=0f || tower.IsCore || Lanes.Objectives.IsProtected(j) ||
                    TeamPlay&&HasLaneGuard(team,tower.Route))continue;
                float travel=Vector2.DistanceSquared(actor.Position,tower.Position);
                if(travel>=best)continue;
                bool covered=false;
                for(int ally=0;ally<PlayerCount;ally++)
                {
                    if(ally==i || hp[ally]<=0f || motion.HeroAt(ally).Spec.Team!=team ||
                       hp[ally]/MaxHealth(ally)<rules.retreat_hp_frac)continue;
                    float dist=Vector2.DistanceSquared(motion.HeroAt(ally).Position,tower.Position);
                    if(dist<close*close || (PositionRole(ally) is ArenaRole.Roam or ArenaRole.Jungle &&
                       UsesTactics(ally) && hp[ally]/MaxHealth(ally)>=rules.objective_min_hp_frac &&
                       (dist<travel || (dist==travel && role==ArenaRole.Jungle)) &&
                       AvailableToCover(ally) &&
                       Target(ally,tacticalEngageRange,out _)<0))
                    {covered=true;break;}
                }
                if(covered)continue;
                if(!Lanes.TryVisiblePush(this,team,tower,out var point))continue;
                var force = TacticalCountsAt(i, point, close);
                if (force.VisibleEnemies > force.Allies) continue;
                best=travel;
                intercept=point;
                found=true;
            }
            return found;
        }

        // A roaming companion can screen a laner from nearby cover before
        // contact. Inputs are friendly positions, fixed brush and public towers.
        internal Vector2? EscortCover(int i,int ally,TacticsRules rules)
        {
            if(!UsesTeamVision || Lanes==null || PositionRole(i)!=ArenaRole.Roam ||
                ally<0 || hp[ally]<=0f || hp[i]<=0f)return null;
            var actor=motion.HeroAt(i);var escort=motion.HeroAt(ally);
            int team=actor.Spec.Team;
            if(escort.Spec.Team!=team || Vector2.DistanceSquared(actor.Position,escort.Position)>
                rules.tactical_group_radius*rules.tactical_group_radius)return null;
            var onward=EconomyCore(1-team)-escort.Position;
            float best=float.PositiveInfinity;Vector2? chosen=null;
            foreach(var zone in brush)
            {
                var off=zone.Center-escort.Position;
                float gap=off.LengthSquared();
                if(gap>rules.ambush_target_radius*rules.ambush_target_radius ||
                    Vector2.Dot(off,onward)<0f)continue;
                float walk=Vector2.DistanceSquared(actor.Position,zone.Center);
                if(walk>rules.ambush_seek_radius*rules.ambush_seek_radius || gap+walk>=best ||
                   !motion.IsBodyLegal(zone.Center,actor.Spec.BodyRadius) ||
                   !motion.ClearSight(actor.Position,zone.Center) || !motion.ClearSight(zone.Center,escort.Position) ||
                   Lanes.BotUnderUncoveredTower(team,zone.Center,rules.tower_range,rules.tower_low_hp_frac))continue;
                best=gap+walk;chosen=zone.Center;
            }
            return chosen;
        }

        private Vector2? AmbushApproach(int i,int foe,TacticsRules rules,float preference=0f)
        {
            if(!UsesTeamVision||foe<0||!CanSeeHero(motion.HeroAt(i).Spec.Team,foe)||
                PositionRole(i) is not (ArenaRole.Jungle or ArenaRole.Roam))return null;
            var actor=motion.HeroAt(i);var target=motion.HeroAt(foe);
            if(BrushAt(actor.Position)>=0||Vector2.Distance(actor.Position,target.Position)<=attacks[i].Range+1.5f)return null;
            // Choose between deeper cover and the forward edge. Never point
            // outside the ellipse or spend more than one extra metre on a detour.
            float detour=2f+preference;
            float depth=.64f+.16f*preference;
            float best=float.PositiveInfinity;Vector2? chosen=null;
            foreach(var zone in brush)
            {
                // Enter on the useful side of elongated cover. A centre-only
                // waypoint can send the scout back towards the jungle.
                var offset=(target.Position-zone.Center)/zone.Radii;
                var entry=zone.Center+zone.Radii*offset*(depth/Math.Max(1f,offset.Length()));
                float approach=Vector2.Distance(actor.Position,entry),toFoe=Vector2.Distance(entry,target.Position);
                if(approach>rules.ambush_seek_radius||toFoe>rules.ambush_target_radius||
                    toFoe+approach>Vector2.Distance(actor.Position,target.Position)+detour||
                    !motion.IsBodyLegal(entry,actor.Spec.BodyRadius)||
                    !motion.ClearSight(actor.Position,entry) || !motion.ClearSight(entry,target.Position) ||
                    Lanes?.BotUnderUncoveredTower(actor.Spec.Team,entry,rules.tower_range,rules.tower_low_hp_frac)==true)continue;
                if(Squad(actor.Spec.Team) && !SafeFlank(i,entry,rules))continue;
                float score=approach+toFoe*(.5f+.25f*preference);
                if(score>=best)continue;best=score;chosen=entry;
            }
            return chosen;
        }

        private bool TryFollowTacticalSignal(int i,TacticsRules rules,out Vector2 direction)
        {
            direction=Vector2.Zero;
            var actor=motion.HeroAt(i);int team=actor.Spec.Team;
            var calls=TacticalSignals(team);
            bool squad=Squad(team);
            // Give retreat priority over a newer attack or attention ping.
            if(squad)
            {
                for(int n=calls.Count-1;n>=0;n--)
                {
                    var retreat=calls[n];
                    if(retreat.Kind!=TacticalSignalKind.Retreat || retreat.Sender==i ||
                       TickIndex-retreat.Tick>=TacticalSignalLifetimeTicks ||
                       Vector2.Distance(actor.Position,retreat.Point)>rules.signal_retreat_radius)continue;
                    intentions[i]=BotIntent.Retreat;
                    retreatUntil[i]=retreat.Tick+TacticalSignalLifetimeTicks;
                    var home=recallData?.Fountain(team)??EconomyCore(team);
                    direction=SafeApproach(actor,StopNear(actor.Position,home,rules.fountain_stop_dist),rules);
                    return true;
                }
                if(!ReadyForCall(i,team))return false;
            }
            // Only own team's explicit pings. A location can be unknown;
            // it is a rally destination, never a hidden entity lookup.
            for(int n=calls.Count-1;n>=0;n--)
            {
                var call=calls[n];
                if(call.Sender==i||TickIndex-call.Tick>=TacticalSignalLifetimeTicks)continue;
                float distance=Vector2.Distance(actor.Position,call.Point);
                if(call.Kind==TacticalSignalKind.Retreat&&distance<=rules.signal_retreat_radius)
                {
                    intentions[i]=BotIntent.Retreat;
                    if (TeamPlay) retreatUntil[i]=Math.Max(retreatUntil[i],call.Tick+TacticalSignalLifetimeTicks);
                    Vector2 home=recallData?.Fountain(team)??EconomyCore(team);
                    direction=SafeApproach(actor,StopNear(actor.Position,home,rules.fountain_stop_dist),rules);return true;
                }
                if(call.Kind==TacticalSignalKind.Attention&&PositionRole(i)!=ArenaRole.Roam)continue;
                if(call.Kind is not (TacticalSignalKind.Attention or TacticalSignalKind.Attack)||
                    distance>rules.signal_help_radius||hp[i]/MaxHealth(i)<rules.signal_response_min_hp)continue;
                // At most the nearest eligible allies answer; keep other
                // lanes staffed and never issue a universal five-man chase.
                int ahead=0;
                for(int j=0;j<PlayerCount;j++)
                {
                    if(j==i||j==call.Sender||!UsesTactics(j)||hp[j]<=0f||recovering[j]||
                        motion.HeroAt(j).Spec.Team!=team||hp[j]/MaxHealth(j)<rules.signal_response_min_hp)continue;
                    if(squad && !ReadyForCall(j,team))continue;
                    if(call.Kind==TacticalSignalKind.Attention&&PositionRole(j)!=ArenaRole.Roam)continue;
                    float other=Vector2.Distance(motion.HeroAt(j).Position,call.Point);
                    if(other<distance||(other==distance&&j<i))ahead++;
                }
                if(ahead>=Math.Max(1,rules.signal_help_limit))continue;
                intentions[i]=BotIntent.Signal;
                // Change only where an eligible responder stops. The ping's
                // radius, expiry, nearest-member cap and retreat stay authoritative.
                float stop=Math.Max(1f,attacks[i].Range*.7f);
                direction=SafeApproach(actor,StopNear(actor.Position,call.Point,stop),rules);
                if(HasCombatModel(i))
                {
                    var near=TacticalCountsAt(i,call.Point,rules.tactical_group_radius);
                    float support=LearnedCombat(i,3,1f,Math.Clamp((near.Allies-near.VisibleEnemies)*.5f,-1f,1f));
                    float rally=Math.Max(1f,attacks[i].Range*(.7f-.15f*support));
                    if(rally!=stop)
                    {
                        var step=SafeApproach(actor,StopNear(actor.Position,call.Point,rally),rules);
                        if(step!=direction)RecordCombatChoice(i,3);
                        direction=step;
                    }
                }
                return true;
            }
            return false;
        }

        private Vector2 TacticalMove(int i)
        {
            var rules = tactics!;
            var actor = motion.HeroAt(i);
            int team = actor.Spec.Team;
            var from = actor.Position;
            float health = hp[i] / MaxHealth(i);
            bool roleTactics=rules.map_tactical_roles&&Lanes?.HasThreeRoutes==true&&PositionRole(i).HasValue;
            var local=roleTactics?LocalTacticalCounts(i,rules.tactical_group_radius):(1,0);
            var model = team == 0 ? blueModel : redModel;
            var adjust = roleTactics && model != null && UsesTeamVision
                ? new BotAdjustment(model, health, local.Item1, local.Item2, attacks[i].Range,
                    mapRoles[i], TickIndex < roleOpeningTicks, modelInfluence)
                : default;
            float pursuit = tacticalEngageRange * (1f + rules.pursuit_span * adjust.Pursuit);
            // Target returns its search radius when no foe is found. A shorter chase
            // must still check the objective safety perimeter, even in an empty lane.
            if (adjust.Pursuit < 0f) pursuit = Math.Max(rules.objective_foe_dist, pursuit);
            float objectiveHp = Math.Clamp(rules.objective_min_hp_frac + rules.objective_span * adjust.Objective, 0f, 1f);
            int foe = Target(i, pursuit, out float combatDistance);
            if (portDefenseFocus)
                foe = DefensiveFocus(i, actor, rules, out combatDistance);
            if (TeamPlay)
            {
                int shared=SharedFoe(i,pursuit,true,out float range);
                if (shared>=0) { foe=shared; combatDistance=range; }
            }
            intentions[i] = BotIntent.Lane;
            objectiveTargets[i] = null;

            bool groupedTank=roleTactics&&economyRoles?[i]=="tank"&&local.Item1>=2&&local.Item2<=local.Item1+1;
            float retreat=groupedTank?rules.tank_group_retreat_frac:rules.retreat_hp_frac;
            float resume=groupedTank?rules.tank_group_return_frac:rules.return_hp_frac;
            if (adjust.Retreat != 0f)
                retreat = Math.Clamp(retreat + rules.retreat_span * adjust.Retreat, 0f, resume);
            recovering[i] = health < (recovering[i] ? resume : retreat);
            // Resolve active retaliation before rally, wave cover and recall.
            // A bot only reacts to a lock on itself, never a hidden target.
            if(roleTactics&&health<rules.tower_disengage_hp_frac)
            {
                int locked=Lanes!.FocusedTower(i,actor);
                if(locked>=0)
                {
                    lastThreat[i]=locked;
                    breakUntil[i]=TickIndex+Lanes.DefenseCycle(locked);
                }
                // Leave a margin and wait one firing cycle before returning.
                // A wounded bot already retreating to base must not stop here.
                if(locked>=0||(!recovering[i]&&TickIndex<breakUntil[i]))
                {
                    var threat=Lanes.Objectives.BuildingAt(lastThreat[i]);
                    var away=from-threat.Position;
                    float edge=Lanes.DefenseReach(lastThreat[i])+actor.Spec.BodyRadius;
                    float safe=edge+Math.Max(rules.approach_margin,actor.Spec.MoveSpeed*.25f);
                    if(threat.Health>0f&&away.LengthSquared()>.00001f&&away.LengthSquared()<(safe+1f)*(safe+1f))
                    {
                        intentions[i]=BotIntent.Retreat;
                        return locked>=0||away.LengthSquared()<safe*safe
                            ? AvoidLair(team,from,away,rules) : Vector2.Zero;
                    }
                }
            }
            if (recovering[i])
            {
                intentions[i] = BotIntent.Retreat;
                var home = recallData?.Fountain(team) ?? EconomyCore(team);
                var homeDelta = home - from;
                if (recall != null && recallData is { enabled: true } recallRules &&
                    recallRules.bot_clearance > 0f && recallRules.bot_min_fountain_distance > 0f)
                {
                    bool safe = Target(i, recallRules.bot_clearance, out _) < 0;
                    bool tooFar = homeDelta.LengthSquared() >
                        recallRules.bot_min_fountain_distance * recallRules.bot_min_fountain_distance;
                    recall.Input(i, TickIndex + 1, safe && tooFar, !safe || RecallBlocked(i, TickIndex + 1), AtFountain(i));
                    if (recall.Active(i)) return Vector2.Zero;
                }
                return homeDelta.LengthSquared() <= rules.fountain_stop_dist * rules.fountain_stop_dist
                    ? Vector2.Zero : AvoidLair(team, from, homeDelta, rules);
            }

            if (TeamPlay && TickIndex<retreatUntil[i])
            {
                intentions[i]=BotIntent.Retreat;
                return SafeApproach(actor,StopNear(from,recallData?.Fountain(team)??EconomyCore(team),rules.fountain_stop_dist),rules);
            }
            if(TeamPlay)
            {
                if(baseGuard[team]==i&&ExecuteTeamOrder(i,rules,foe,out var defend))return defend;
                if(LeaveLair(i,team,rules,out var exit))return exit;
                if(orders[team].Task==TeamTask.Withdraw&&ExecuteTeamOrder(i,rules,foe,out var fallback))return fallback;
                if(CoverMove(i,team,rules,out var coverStep))return coverStep;
            }
            if(roleTactics&&TryFollowTacticalSignal(i,rules,out var signalled))
            {
                if(Squad(team) && intentions[i]==BotIntent.Signal && TryLearnedDodge(i,rules,out var sidestep))
                    return sidestep;
                return signalled;
            }
            if(TeamPlay&&foe<0&&FollowRally(i,team,rules,out var muster))return muster;
            if(roleTactics && (!TeamPlay || orders[team].Task!=TeamTask.Withdraw || !orders[team].Includes(i)) &&
                TryLearnedDodge(i,rules,out Vector2 evade))return evade;
            if(TeamPlay && TickIndex<roleOpeningTicks && mapRoles[i]==ArenaRole.Gold && foe>=0 &&
                GoldCover(i,foe,health,rules,out var screenMove))
            {
                // Keep firing while backing up. This short disengagement does
                // not latch the walk-to-fountain state or suppress the next wave.
                intentions[i]=BotIntent.Fight;
                return SafeApproach(actor,screenMove,rules);
            }
            if(TeamPlay && ExecuteTeamOrder(i,rules,foe,out var teamMove))return teamMove;
            if(TeamPlay&&RespondToRiver(i,team,rules,out var riverStep))return riverStep;
            if(TeamPlay&&VisitMove(i,team,rules,out var rotation))return rotation;
            var positionRole=PositionRole(i);
            if(roleTactics && foe<0 && health>=objectiveHp && TickIndex>roamMidTicks &&
                (!TeamPlay || orders[team].Task!=TeamTask.Defend) &&
               TryGuardLane(i,rules,out var intercept))
            {
                intentions[i]=BotIntent.Defend;
                return SafeApproach(actor,StopNear(from,intercept,Math.Max(.1f,attacks[i].Range-rules.approach_margin)),rules);
            }
            if (TeamPlay && foe < 0 && TryFieldMove(i, rules, out var fieldMove)) return fieldMove;
            bool openingRole = positionRole.HasValue && TickIndex < roleOpeningTicks;
            if (openingRole && positionRole == ArenaRole.Jungle && foe < 0 && health >= rules.camp_min_hp_frac &&
                OwnJungleCamp(team, from) is { } ownCamp)
            {
                intentions[i] = BotIntent.Camp;
                objectiveTargets[i] = ownCamp.Target;
                return SafeApproach(actor, StopNear(from, ownCamp.Position,
                    ownCamp.Target == null ? .25f : Math.Max(.1f, attacks[i].Range + ownCamp.Radius - rules.approach_margin)), rules);
            }
            if (openingRole && positionRole == ArenaRole.Roam && foe < 0)
            {
                var escortRole = TickIndex < roamMidTicks ? ArenaRole.Mid : ArenaRole.Gold;
                int ally = TeamPlay?escorts[team]:AllyAtRole(i, team, escortRole);
                if (ally >= 0&&!Away(ally))
                {
                    if(roleTactics && TickIndex>roamMidTicks && EscortCover(i,ally,rules) is {} screen)
                    {
                        intentions[i]=TeamPlay ? BotIntent.Escort : BotIntent.Ambush;
                        return SafeApproach(actor,StopNear(from,screen,actor.Spec.BodyRadius),rules);
                    }
                    intentions[i] = BotIntent.Opening;
                    return SafeApproach(actor, StopNear(from, motion.HeroAt(ally).Position, roamFollow), rules);
                }
            }

            float lane = Lanes is { HasThreeRoutes: true }
                ? positionRole.HasValue ? Lanes.PositionRoleRoute(positionRole.Value) : Lanes.AssignedRoute(actor.Spec.Slot)
                : AssignedLane(actor, rules);
            if (openingReleased.Length > i && !openingReleased[i])
            {
                if (Lanes!.BotWaitForFirstWave(team, lane, rules.opening_staging_z, TickIndex))
                {
                    intentions[i] = BotIntent.Opening;
                    if (foe >= 0 && combatDistance <= attacks[i].Range) return Vector2.Zero;
                    return Lanes.HasThreeRoutes ? SafeApproach(actor, Lanes.RouteApproach(team,from,lane,true),rules) : OpeningRoute(actor, lane, rules);
                }
                openingReleased[i] = true;
            }

            if (TeamPlay && openingRole && positionRole == ArenaRole.Gold && foe < 0 && local.Item1 == 1 &&
                HoldGoldAdvance(i, actor)) return Vector2.Zero;

            if ((!openingRole || positionRole == ArenaRole.Jungle || positionRole == ArenaRole.Roam) &&
                Neutrals is { } nearby && nearby.RiverTactics is { } river && health >= river.min_hp_frac)
            {
                var spirit = nearby.Spirit is { Alive: true } live &&
                    (!UsesTeamVision || CanSeePoint(team, live.Position, live.Radius)) ? live : null;
                var target = spirit?.Position ?? nearby.NextSpiritPosition(TickIndex, river.approach_notice_sec);
                if (target.HasValue && (!TeamPlay||!riverPairs[team].Live) && IsRiverCandidate(i, team, target.Value, river) &&
                    (!releaseEarlyRiverRally || spirit != null ||
                        Vector2.DistanceSquared(from, target.Value) > river.rally_radius * river.rally_radius))
                {
                    intentions[i] = BotIntent.River;
                    if (TeamPlay && (spirit == null || !CanFinishSpirit(i, spirit, BasicPreview(i))) &&
                        RiverScreen(i,target.Value,rules,out var regroup))
                        return SafeApproach(actor,regroup,rules);
                    objectiveTargets[i] = spirit;
                    float stop = spirit == null ? river.rally_radius : Math.Max(.1f, attacks[i].Range + spirit.Radius - rules.approach_margin);
                    return SafeApproach(actor, StopNear(from, target.Value, stop), rules);
                }
            }

            if (foe < 0 && combatDistance >= rules.objective_foe_dist)
            {
                if (Guardian is { Alive: true } boss && health >= objectiveHp &&
                    CanContestGuardian(team, boss.Position, rules) &&
                    (!TeamPlay || CanJoinGuardian(i,team,boss.Position,rules)))
                {
                    intentions[i] = BotIntent.Guardian;
                    float reach = Math.Min(boss.Balance.attack_range + actor.Spec.BodyRadius,
                        attacks[i].Range + boss.Radius) - rules.approach_margin;
                    return SafeApproach(actor, StopNear(from, boss.Position, Math.Max(.1f, reach)), rules, ignoreLair: true);
                }

                if (health >= rules.camp_min_hp_frac && economyRoles != null && Neutrals != null &&
                    (positionRole.HasValue ? positionRole == ArenaRole.Jungle :
                        Array.IndexOf(rules.camp_roles, economyRoles[i]) >= 0))
                {
                    (Vector2 Position, float Radius, NeutralObjectives.Monster? Target)? wanted = null;
                    float best = rules.camp_detour_dist * rules.camp_detour_dist;
                    foreach (var camp in Neutrals.Monsters)
                    {
                        if (!TryKnownCamp(team, camp, out var position, out var target) ||
                            TeamPlay && Vector2.Dot(camp.Home,EconomyCore(team))<=0f) continue;
                        float d = Vector2.DistanceSquared(from, position);
                        if (d >= best) continue;
                        best = d; wanted = (position, camp.Radius, target);
                    }
                    if (wanted is { } known)
                    {
                        intentions[i] = BotIntent.Camp;
                        objectiveTargets[i] = known.Target;
                        return SafeApproach(actor, StopNear(from, known.Position, known.Target == null ? .25f : Math.Max(.1f, attacks[i].Range + known.Radius - rules.approach_margin)), rules);
                    }
                }
            }

            if(TeamPlay&&foe<0&&positionRole==ArenaRole.Jungle&&Neutrals!=null&&
                OwnJungleCamp(team,from)==null&&NearestFitAlly(i,rules.roam_escort_radius) is int backup&&backup>=0)
            {
                intentions[i]=BotIntent.Escort;
                return SafeApproach(actor,StopNear(from,motion.HeroAt(backup).Position,roamFollow),rules);
            }

            if (portWaveSiege && Lanes != null && health >= objectiveHp &&
                (foe < 0 || (combatDistance > attacks[i].Range &&
                    !Lanes.BotNearThreatenedTower(team, from, motion.HeroAt(foe).Position, rules.defend_dist, rules.tower_range))) &&
                Lanes.TryBotWaveSiege(team, from, lane, rules.tower_range, rules.lane_join_dist, out int siege))
            {
                intentions[i] = BotIntent.Siege;
                siegeTargets[i] = siege;
                var target = Lanes.Objectives.BuildingAt(siege);
                float reach = Math.Max(.1f, attacks[i].Range + Lanes.KitBuildingRadius(siege) - rules.approach_margin);
                return SafeApproach(actor, StopNear(from, target.Position, reach), rules);
            }

            if(roleTactics)
            {
                bool roam=positionRole==ArenaRole.Roam;
                int anchor=roam||local.Item2>=local.Item1+Math.Max(1,rules.outnumbered_margin)?EscortAnchor(i,rules):-1;
                if(foe>=0&&local.Item2>=local.Item1+Math.Max(1,rules.outnumbered_margin)&&
                    health<rules.outnumbered_health_frac)
                {
                    intentions[i]=BotIntent.Retreat;
                    Vector2 safe=anchor>=0?motion.HeroAt(anchor).Position:recallData?.Fountain(team)??EconomyCore(team);
                    return SafeApproach(actor,StopNear(from,safe,1.5f),rules);
                }
                if(roam&&anchor>=0)
                {
                    var escort=motion.HeroAt(anchor);float distance=Vector2.Distance(escort.Position,from);
                    if(foe<0 && EscortCover(i,anchor,rules) is {} screen)
                    {
                        intentions[i]=TeamPlay ? BotIntent.Escort : BotIntent.Ambush;
                        return SafeApproach(actor,StopNear(from,screen,actor.Spec.BodyRadius),rules);
                    }
                    if(foe<0||(local.Item1<2&&combatDistance>attacks[i].Range&&hp[foe]/MaxHealth(foe)>.25f))
                    {
                        if(distance>roamFollow)
                        {
                            intentions[i]=BotIntent.Escort;
                            return SafeApproach(actor,StopNear(from,escort.Position,roamFollow),rules);
                        }
                    }
                    if(foe>=0&&economyRoles?[i]=="support"&&combatDistance<rules.support_kite_range&&
                        local.Item1>=2&&distance<=rules.tactical_group_radius)
                    {
                        intentions[i]=BotIntent.Fight;
                        Vector2 away=from-motion.HeroAt(foe).Position;
                        Vector2 toAlly=escort.Position-from;
                        return SafeApproach(actor,away+toAlly*.6f,rules);
                    }
                }
                if(!TeamPlay&&foe>=0&&health>.65f&&local.Item1>=2&&
                    AmbushApproach(i,foe,rules) is {} cover)
                {
                    intentions[i]=BotIntent.Ambush;
                    return SafeApproach(actor,cover-from,rules);
                }
            }

            if(TeamPlay&&LimitPursuit(i,team,foe,rules,out var homeStep))return homeStep;
            if (foe >= 0)
            {
                var enemy = motion.HeroAt(foe);
                bool unsafeDive = portLaneCare && Lanes != null &&
                    hp[foe] / MaxHealth(foe) > rules.dive_finish_hp_frac &&
                    Lanes.BotUnderUncoveredTower(team, enemy.Position, rules.tower_range, rules.tower_low_hp_frac);
                if (!unsafeDive)
                {
                    intentions[i] = BotIntent.Fight;
                    if (TeamPlay && GuardPartnerStep(i, foe, out var guard))
                        return SafeApproach(actor, guard, rules);
                    if (roleTactics && positionRole is ArenaRole.Gold or ArenaRole.Mid &&
                        RangedSpacing(i, foe, combatDistance, rules, adjust.Spacing, out var step))
                        return SafeApproach(actor, step, rules);
                    var toward = combatDistance <= attacks[i].Range ? Vector2.Zero : enemy.Position - from;
                    return SafeApproach(actor, toward, rules);
                }
            }

            if (Lanes == null) return Vector2.Zero;
            if (!portLaneCare) return Lanes.Approach(actor);
            if (!Lanes.TryBotSiegeGoal(team, from, lane, rules.off_lane_penalty, out var goal, out float radius))
                return Vector2.Zero;
            var push = StopNear(from, goal, Math.Max(.1f, attacks[i].Range + radius - rules.approach_margin));
            if (Lanes.HasThreeRoutes && Vector2.DistanceSquared(from,goal) > (rules.tower_range+1f)*(rules.tower_range+1f))
                return SafeApproach(actor, Lanes.RouteApproach(team,from,lane,false),rules);
            return SafeApproach(actor, Lanes.HasThreeRoutes ? push : JoinLane(from, goal, push, lane, rules.lane_join_dist, rules.lane_width), rules);
        }

        private static float AssignedLane(MatchMotion.HeroState actor, TacticsRules rules) =>
            actor.Spec.Slot < 0f ? -rules.lane_x : actor.Spec.Slot > 0f ? rules.lane_x :
                actor.Spec.Id % 2 == 0 ? rules.lane_x : -rules.lane_x;

        private Vector2 OpeningRoute(MatchMotion.HeroState actor, float lane, TacticsRules rules)
        {
            var from = actor.Position;
            float side = actor.Spec.Team == 0 ? -1f : 1f;
            float turnAt = rules.opening_staging_z + rules.lane_join_dist * .5f;
            // Bypass the friendly towers from the outside, then join behind the lane's wave.
            float corridor = lane + Math.Sign(lane) * (2f * rules.lane_width + actor.Spec.BodyRadius);
            var goal = side * from.Y > turnAt ? new Vector2(corridor, side * (turnAt - rules.lane_width)) :
                new Vector2(lane, side * rules.opening_staging_z);
            return SafeApproach(actor, StopNear(from, goal, rules.approach_margin), rules);
        }

        internal static Vector2 JoinLane(Vector2 from, Vector2 goal, Vector2 push, float lane, float joinDistance, float width)
        {
            if (push.LengthSquared() < .000001f || Math.Abs(goal.Y - from.Y) <= joinDistance ||
                Math.Abs(from.X - lane) <= width) return push;
            return new Vector2(lane - from.X, Math.Sign(goal.Y - from.Y) * 2f);
        }

        private Vector2 SafeApproach(MatchMotion.HeroState actor, Vector2 movement, TacticsRules rules, bool ignoreLair = false)
        {
            if (!portLaneCare) return movement;
            if (Lanes != null) movement = Lanes.BotRespectTowers(actor.Spec.Team, actor.Position, movement,
                rules.tower_range, rules.tower_low_hp_frac, actor.Spec.BodyRadius);
            return ignoreLair ? movement : AvoidLair(actor.Spec.Team, actor.Position, movement, rules);
        }

        private Vector2 AvoidLair(int team, Vector2 from, Vector2 movement, TacticsRules rules)
        {
            if (!portLaneCare || Guardian is not { Alive: true } boss ||
                !CanSeeGuardian(team) || movement.LengthSquared() < .000001f) return movement;
            float lair = boss.LairRadius + rules.lair_margin;
            var off = from - boss.Position;
            float distance = off.Length();
            if (distance > lair + 1f) return movement;
            var radial = distance > .01f ? off / distance : Vector2.UnitX;
            if (Vector2.Dot(movement, radial) >= 0f) return movement;
            var tangent = new Vector2(-radial.Y, radial.X);
            if (Vector2.Dot(tangent, movement) < 0f) tangent = -tangent;
            return tangent + radial * Math.Clamp((lair - distance) / lair, 0f, 1f);
        }

        private int DefensiveFocus(int index, MatchMotion.HeroState actor, TacticsRules rules, out float edge)
        {
            int found = -1;
            edge = float.PositiveInfinity;
            float best = float.PositiveInfinity;
            int team = actor.Spec.Team;
            for (int j = 0; j < hp.Length; j++)
            {
                if (hp[j] <= 0f) continue;
                var enemy = motion.HeroAt(j);
                if (enemy.Spec.Team == team || !CanSeeHero(team, j)) continue;
                float distance = Vector2.Distance(actor.Position, enemy.Position);
                if (distance >= tacticalEngageRange && (distance >= rules.defend_dist || Lanes == null ||
                    !Lanes.BotNearThreatenedTower(team, actor.Position, enemy.Position, rules.defend_dist, rules.tower_range))) continue;
                float score = distance + rules.focus_hp_weight * EffectiveDurability(index,j) / MaxHealth(index);
                if (distance <= attacks[index].Range + 1f) score -= rules.focus_reach_bonus;
                if (score >= best - .0001f) continue;
                best = score;
                found = j;
                edge = Math.Max(0f, distance - enemy.Spec.BodyRadius);
            }
            return found;
        }

        // Three opening distances relative to the wave. The allied draft
        // sets the offset. Both sides use the same match rotation, so a
        // particular support does not always get the initiative.
        internal bool HoldGoldAdvance(int i, MatchMotion.HeroState actor)
        {
            int team = actor.Spec.Team;
            int escort = AllyAtRole(i, team, ArenaRole.Roam);
            uint style = HeroKey(escort) switch { "tikhon" => 2u, "ratibor" => 1u, _ => 0u };
            float lead = ((style + combatOrderSalt % 3u) % 3u) switch
            {
                2u => tactics!.support_kite_range,
                1u => actor.Spec.BodyRadius,
                _ => -actor.Spec.BodyRadius * 2f
            };
            return Lanes!.AheadOfWave(team, ArenaRoles.Route(ArenaRole.Gold), actor.Position, lead);
        }

        // Separate lane pressure from hero focus. Thin a larger enemy wave,
        // freeze an uncontested lead by last-hitting, and keep the normal
        // combat priority when a hero is within basic attack range.
        internal enum WaveAction { Normal, Hold, Clear }
        internal WaveAction GoldWaveAction(int i, float reach, out LaneCombat.Creep? target)
        {
            target = null;
            if (TickIndex >= roleOpeningTicks || !TeamPlay || PositionRole(i) != ArenaRole.Gold ||
                Intent(i) is not (BotIntent.Lane or BotIntent.Fight) || Target(i, reach, out _) >= 0)
                return WaveAction.Normal;
            var actor = motion.HeroAt(i);
            int team = actor.Spec.Team;
            int friendly = 0, enemy = 0;
            float radius = tactics!.team_focus_radius;
            for (int k = 0; k < Lanes!.Creeps.Count; k++)
            {
                var c = Lanes.Creeps[k];
                if (c.Route != ArenaRoles.Route(ArenaRole.Gold) || c.Health <= 0f || c.IsSummon) continue;
                float gap = Vector2.DistanceSquared(actor.Position, c.Position);
                if (gap > radius * radius) continue;
                if (c.Team == team) { friendly++; continue; }
                if (!CanSeePoint(team, c.Position, c.BodyRadius)) continue;
                enemy++;
                if (gap <= (reach+c.BodyRadius)*(reach+c.BodyRadius) &&
                    (target == null || c.Health < target.Health)) target = c;
            }
            if (target == null) return WaveAction.Normal;
            if (enemy > friendly) return WaveAction.Clear;
            if (friendly > enemy && LocalTacticalCounts(i, radius) == (1, 0) &&
                !Lanes.BotNearThreatenedTower(team, actor.Position, target.Position, tactics.defend_dist, tactics.tower_range))
                return WaveAction.Hold;
            return WaveAction.Normal;
        }

        private bool GoldCover(int i,int foe,float health,TacticsRules r,out Vector2 move)
        {
            move=Vector2.Zero;
            if(rosterKits.Length<=i||rosterKits[i].Spec?.id is not ("strizh" or "veya"))return false;
            var actor=motion.HeroAt(i);
            var pos=actor.Position;
            int team=actor.Spec.Team;
            var enemy=motion.HeroAt(foe);
            bool exposed = health<r.outnumbered_health_frac &&
                (RecentAlliedHeroCombat(team,i)||Vector2.Distance(pos,enemy.Position)<r.team_focus_radius);
            if(!InHostileVolley(i) && !exposed)return false;
            // Do not turn toward a flanker to reach a distant tower.
            var away=pos-enemy.Position;
            float best=r.defend_dist*r.defend_dist;
            for(int b=0;b<Lanes!.Objectives.BuildingCount;b++)
            {
                var tower=Lanes.Objectives.BuildingAt(b);
                if(tower.Team!=team||tower.IsCore||tower.Route!=ArenaRoles.Route(ArenaRole.Gold)||tower.Health<=0f)continue;
                var delta=tower.Position-pos;
                float gap=delta.LengthSquared();
                if(gap>=best||Vector2.Dot(delta,away)<0f)continue;
                best=gap;
                move=gap>r.support_kite_range*r.support_kite_range ? delta : Vector2.Zero;
            }
            return best<r.defend_dist*r.defend_dist;
        }

        // A public announcement gives us a location, not vision. Wait on
        // our side if the approach would feed a lone bot into a visible
        // group. Preserve River intent: a ready defensive shot is still legal.
        // Move between shots when a shorter-ranged pursuer can close the gap.
        // Maintain the selected target in range even if a different foe dives.
        private bool RangedSpacing(int i,int foe,float edge,TacticsRules rules,float spacing,out Vector2 move)
        {
            move=Vector2.Zero;
            float reach=attacks[i].Range;
            if(cooldown[i]<=AttackReadyThreshold || edge>=reach || rules.preferred_dist_frac<=0f)return false;
            var actor=motion.HeroAt(i);
            float closest=float.PositiveInfinity;
            float preferred = Math.Clamp(rules.preferred_dist_frac + rules.spacing_span * spacing,
                rules.too_close_frac, 1f);
            for(int j=0;j<PlayerCount;j++)
            {
                if(attacks[j].Range>=reach || !VisibleFoe(actor.Spec.Team,j))continue;
                var other=motion.HeroAt(j);
                var away=actor.Position-other.Position;
                float distance=away.Length();
                float gap=distance-other.Spec.BodyRadius;
                float danger=distance-attacks[j].Range-actor.Spec.BodyRadius;
                if(gap>=reach*preferred || danger>=closest ||
                    (gap>reach*rules.too_close_frac && danger>other.Spec.MoveSpeed*cooldown[i]))continue;
                closest=danger;
                move=away;
            }
            if(move.LengthSquared()<.000001f)return false;
            var target=motion.HeroAt(foe);
            float speed=actor.Spec.MoveSpeed*MovementSpeedFactor(i,TickIndex+1);
            var next=motion.MoveOtherBody(actor.Position,Vector2.Normalize(move)*(speed/MatchMotion.TickRate),
                actor.Spec.BodyRadius);
            return Vector2.Distance(next,target.Position)<=reach+target.Spec.BodyRadius;
        }

        private bool CanFinishSpirit(int i,NeutralObjectives.Monster spirit,float hit)
        {
            if(PositionRole(i)==ArenaRole.Jungle && Neutrals is { RetributionEnabled:true } river &&
                river.RetributionReadyAt(i)<=TickIndex)hit+=river.RetributionDamage(TickIndex);
            return spirit.Health<=hit;
        }

        private bool RiverScreen(int i,Vector2 site,TacticsRules r,out Vector2 move)
        {
            move=Vector2.Zero;
            var actor=motion.HeroAt(i);
            int team=actor.Spec.Team;
            var projected=TacticalCountsAt(i,site,r.tactical_group_radius);
            var near=LocalTacticalCounts(i,r.tactical_group_radius);
            if(projected.VisibleEnemies<=projected.Allies && near.VisibleEnemies<=near.Allies)return false;
            var home=recallData?.Fountain(team)??EconomyCore(team);
            Vector2 point=site+Direction(home-site,actor.Facing)*r.tactical_group_radius;
            move=StopNear(actor.Position,point,actor.Spec.BodyRadius);
            return true;
        }

        private bool IsRiverCandidate(int i, int team, Vector2 target, NeutralObjectives.RiverBot rules)
        {
            float ownDist = Vector2.DistanceSquared(motion.HeroAt(i).Position, target);
            if (ownDist > rules.join_radius * rules.join_radius || rules.join_limit <= 0) return false;
            int ahead = 0;
            for (int j = 0; j < hp.Length; j++)
            {
                if (j == i || !UsesTactics(j) || hp[j] <= 0f || motion.HeroAt(j).Spec.Team != team ||
                    hp[j] / MaxHealth(j) < Math.Max(rules.min_hp_frac, recovering[j] ? tactics!.return_hp_frac : tactics!.retreat_hp_frac)) continue;
                float d = Vector2.DistanceSquared(motion.HeroAt(j).Position, target);
                if (TeamPlay)
                {
                    if (d > rules.join_radius * rules.join_radius || !CanJoin(j, team) ||
                        (TickIndex < roleOpeningTicks && mapRoles[j] is not (ArenaRole.Jungle or ArenaRole.Roam))) continue;
                    // A healthy jungler with a ready execute gets one of the
                    // limited slots even if a laner stands slightly closer.
                    if (Neutrals is { RetributionEnabled:true } river)
                    {
                        bool mine = mapRoles[i] == ArenaRole.Jungle && river.RetributionReadyAt(i) <= TickIndex;
                        bool theirs = mapRoles[j] == ArenaRole.Jungle && river.RetributionReadyAt(j) <= TickIndex;
                        if (mine != theirs) { if (theirs) ahead++; continue; }
                    }
                }
                if (d < ownDist || (d == ownDist && j < i)) ahead++;
            }
            return ahead < rules.join_limit;
        }

        private bool CanContestGuardian(int team, Vector2 at, TacticsRules rules)
        {
            int allies=PublicAliveCount(team)-(TeamPlay&&baseGuard[team]>=0?1:0),foes=PublicAliveCount(1-team);
            for (int j = 0; j < hp.Length; j++)
            {
                if (hp[j] <= 0f) continue;
                var state = motion.HeroAt(j);
                if (state.Spec.Team == team) continue;
                if (CanSeeHero(team, j) && Vector2.DistanceSquared(state.Position, at) <
                    rules.strazh_foe_clear_dist * rules.strazh_foe_clear_dist) return false;
            }
            return allies >= rules.strazh_min_allies && allies - foes >= rules.strazh_min_lead;
        }

        private static Vector2 StopNear(Vector2 from, Vector2 at, float stop)
        {
            Vector2 v = at - from;
            return v.LengthSquared() <= stop * stop ? Vector2.Zero : v;
        }

        private bool TryTacticalAttack(int index, MatchMotion.HeroState hero, float reach, float damage)
        {
            return Intent(index) switch
            {
                BotIntent.River or BotIntent.Camp => objectiveTargets[index] is { } target &&
                    Neutrals?.TryAttackObjective(this, hero, target, reach, damage) == true,
                BotIntent.Siege => Lanes?.TryBotWaveHit(hero, siegeTargets[index], reach, damage, TickIndex, tactics!.tower_range,index,this) == true,
                BotIntent.Guardian => TryVisibleGuardianAttack(hero,reach,damage),
                _ => false
            };
        }
    }
}

namespace Rubezh.Simulation
{
    public sealed partial class LaneCombat
    {
        internal ArenaRoute TacticalRoute(int route)=>routes[route];
    }

    public sealed partial class OfflineSkirmish
    {
        // The forecast follows the authored lane. Hero routes instead sweep a body
        // over each proposed leg, including any temporary wall at planning time.
        private struct LaneDuty
        {
            internal int Tower,Owner,Guard,Deadline;
            internal bool Requested,UnderFire,OnOurHalf;
            internal Vector2 Intercept;
        }
        private struct Visit
        {
            internal bool Out,Returning;
            internal int Ally,Foe;
            internal uint Until;
            internal Vector2 Next;
        }
        private readonly LaneDuty[,] duties=new LaneDuty[2,3];
        private readonly Visit[,] visits=new Visit[2,2];
        private readonly int[] escorts={-1,-1};
        private readonly bool[] escortChanged=new bool[2];
        private uint[,] emptyThrough=new uint[0,0];

        // A bounded detour is enough for a short rotation. No path means the
        // conservative decision to remain on duty, never an optimistic ETA.
        private Func<int,Vector2,float,bool>? knownVisibility;
        private int WalkTicks(int i,Vector2 from,Vector2 to,float stop,out Vector2 next,bool estimate=false)
        {
            next=from;
            var actor=motion.HeroAt(i);
            float speed=actor.Spec.MoveSpeed*(estimate?1f:MovementSpeedFactor(i,TickIndex+1));
            var visible=knownVisibility??=CanSeePoint;
            bool ClearWalk(Vector2 origin,Vector2 dest,float radius)=>motion.CanWalkKnown(visible,actor.Spec.Team,origin,dest,radius);
            if(speed<=0f)return int.MaxValue;
            float body=actor.Spec.BodyRadius;
            var delta=to-from;
            float distance=delta.Length();
            if(distance<=stop)return 0;
            var direction=delta/distance;
            var end=to-direction*stop;
            float best=float.PositiveInfinity;
            if(ClearWalk(from,end,body)){best=distance-stop;next=end;}
            else
            {
                var middle=(from+end)*.5f;
                var side=new Vector2(-direction.Y,direction.X);
                for(int n=1;n<=4;n++)
                    for(int sign=-1;sign<=1;sign+=2)
                    {
                        var via=middle+side*(sign*n*Math.Max(1f,body*2));
                        float length=Vector2.Distance(from,via)+Vector2.Distance(via,end);
                        if(length>=best || !ClearWalk(from,via,body)||!ClearWalk(via,end,body))continue;
                        if(!estimate&&Lanes!.BotUnderUncoveredTower(actor.Spec.Team,via,tactics!.tower_range,tactics.tower_low_hp_frac))continue;
                        next=via;best=length;
                    }
            }
            return float.IsInfinity(best)?int.MaxValue:(int)Math.Ceiling(best*MatchMotion.TickRate/speed);
        }
        internal static bool RoomToRotate(int outbound,int back,int margin,int wave)=>
            outbound!=int.MaxValue&&back!=int.MaxValue&&(long)outbound+back+margin<=wave;
        private int Owner(int team,int route)
        {
            var role=LaneCombat.LaneRole(route);
            for(int i=0;i<mapRoles.Length;i++)
                if(motion.HeroAt(i).Spec.Team==team&&mapRoles[i]==role)return i;
            return -1;
        }
        private bool Away(int i)=>i<0||hp[i]<=0f||recovering[i]||recall?.Active(i)==true;
        private bool NearRiver(Vector2 p)=>Math.Abs(p.X+p.Y)*.70710678f<=tactics!.tactical_group_radius;
        private int DirectThreat(int team,int ally)
        {
            if(Away(ally))return -1;
            var ward=motion.HeroAt(ally);
            int choice=-1;float best=float.PositiveInfinity;
            for(int j=0;j<hp.Length;j++)
            {
                if(!VisibleFoe(team,j)||blockActionUntil[j]>TickIndex)continue;
                var attacker=motion.HeroAt(j);
                float distance=Vector2.Distance(ward.Position,attacker.Position);
                if(distance>=best||distance>attacks[j].Range+ward.Spec.BodyRadius||
                    !motion.ClearSight(attacker.Position,ward.Position))continue;
                choice=j;best=distance;
            }
            return choice;
        }

        private int OpeningEscort(int team,TacticsRules r)
        {
            int middle=AllyAtRole(-1,team,ArenaRole.Mid);
            if(TickIndex<roamMidTicks)return middle;
            if(!escortChanged[team]&&TickIndex<roamMidTicks+(uint)r.roam_extension_ticks&&DirectThreat(team,middle)>=0)
                return middle;
            escortChanged[team]=true;
            int gold=AllyAtRole(-1,team,ArenaRole.Gold);
            if(!Away(gold))return gold;
            int roam=AllyAtRole(-1,team,ArenaRole.Roam);
            return roam<0?-1:NearestFitAlly(roam,r.roam_escort_radius);
        }
        private int NearestFitAlly(int seat,float radius)
        {
            var actor=motion.HeroAt(seat);
            int selected=-1;float best=radius*radius;
            for(int i=0;i<hp.Length;i++)
            {
                if(i==seat||motion.HeroAt(i).Spec.Team!=actor.Spec.Team||Away(i)||AtFountain(i)||
                    blockActionUntil[i]>TickIndex||hp[i]<MaxHealth(i)*tactics!.retreat_hp_frac)continue;
                float d=Vector2.DistanceSquared(actor.Position,motion.HeroAt(i).Position);
                if(d>best||d==best&&selected>=0)continue;
                best=d;selected=i;
            }
            return selected;
        }
        private LaneDuty Forecast(int team,int route,TacticsRules r)
        {
            var duty=new LaneDuty{Tower=-1,Owner=Owner(team,route),Guard=-1,Deadline=int.MaxValue};
            for(int b=0;b<Lanes!.Objectives.BuildingCount;b++)
            {
                var building=Lanes.Objectives.BuildingAt(b);
                if(building.Team==team&&building.Route==route&&!building.IsCore&&building.Health>0&&
                   !Lanes.Objectives.IsProtected(b)){duty.Tower=b;break;}
            }
            if(duty.Tower<0)return duty;
            var tower=Lanes.Objectives.BuildingAt(duty.Tower);
            var path=Lanes.TacticalRoute(route);
            float home=path.TeamProgress(team,tower.Position);
            for(int n=0;n<Lanes.Creeps.Count;n++)
            {
                var c=Lanes.Creeps[n];
                if(c.Health<=0||c.Team==team||c.IsSummon||c.Route!=route||!CanSeePoint(team,c.Position,c.BodyRadius))continue;
                float progress=path.TeamProgress(team,c.Position);
                if(progress<=path.Length*.5f)duty.OnOurHalf=true;
                float gap=Vector2.Distance(c.Position,tower.Position);
                if(gap<=r.team_focus_radius)duty.UnderFire=true;
                if(progress<home-r.tower_range)continue;
                float distance=Math.Max(0,Math.Max(gap,progress-home)-c.AttackRange-Lanes.KitBuildingRadius(duty.Tower));
                int time=(int)Math.Ceiling(distance*MatchMotion.TickRate/Math.Max(.1f,c.MoveSpeed));
                if(time>=duty.Deadline)continue;
                duty.Deadline=time;duty.Intercept=c.Position;
            }
            int owner=duty.Owner;
            bool absent=Away(owner);
            if(!absent)
            {
                var pos=motion.HeroAt(owner).Position;
                // Respawning or finishing a recall at the fountain does not put
                // the owner back in range. Keep the existing cover request alive
                // until they can defend in person or the visible push is cleared.
                absent=Vector2.Distance(pos,tower.Position)>r.tower_range &&
                    (duties[team,route].Requested||NearRiver(pos)&&
                     (RecentAlliedHeroCombat(team,owner)||DirectThreat(team,owner)>=0));
            }
            // A visible wave on our half offers time to intercept. Waiting for
            // it to enter the tower's immediate vicinity can erase that window.
            duty.Requested=absent&&(duty.OnOurHalf||duty.UnderFire)&&duty.Deadline!=int.MaxValue;
            return duty;
        }
        // Missing the first creep hit rules out a timely substitution, but
        // must not suppress a later response while the tower can still be saved.
        private bool HasLaneGuard(int team,int route)=>
            duties[team,route].Requested&&duties[team,route].Guard>=0;
        private bool Assigned(int team,int i)
        {
            for(int route=0;route<3;route++)
                if(duties[team,route].Requested&&duties[team,route].Guard==i)return true;
            return false;
        }
        private int CoverFor(int team,int route,TacticsRules r,int prev)
        {
            var duty=duties[team,route];
            if(!duty.Requested)return -1;
            int choice=-1,eta=int.MaxValue;
            for(int i=0;i<PlayerCount;i++)
            {
                if(i==duty.Owner||!CanJoin(i,team)||Assigned(team,i)||KitCasting(i,TickIndex)||
                   KitTaunter(i,TickIndex)>=0||TickIndex<rosterKits[i].Rooted||
                   (i!=prev&&RecentAlliedHeroCombat(team,i)))continue;
                if(mapRoles[i] is ArenaRole.Mid or ArenaRole.Gold or ArenaRole.Exp &&
                    duties[team,ArenaRoles.Route(mapRoles[i])].UnderFire)continue;
                if(orders[team].Includes(i)&&orders[team].Task is TeamTask.Intercept or TeamTask.Withdraw)continue;
                var actor=motion.HeroAt(i);
                int ticks=WalkTicks(i,actor.Position,duty.Intercept,Math.Max(.1f,attacks[i].Range-r.approach_margin),out _);
                if(ticks==int.MaxValue||ticks>duty.Deadline&&i!=prev||ticks>eta)continue;
                if(ticks==eta&&(mapRoles[i]!=ArenaRole.Roam||mapRoles[choice]==ArenaRole.Roam))continue;
                choice=i;eta=ticks;
            }
            return choice;
        }
        private void UpdateLaneDuties(int team,TacticsRules r)
        {
            int exp=duties[team,0].Guard,mid=duties[team,1].Guard,gold=duties[team,2].Guard;
            for(int route=0;route<3;route++)duties[team,route]=Forecast(team,route,r);
            for(int route=0;route<3;route++)
            {
                int prev=TickIndex==0?-1:route==0?exp:route==1?mid:gold;
                int next=CoverFor(team,route,r,prev);
                duties[team,route].Guard=next;
                if(prev==next)continue;
                if(prev>=0)TeamDecision?.Invoke(TeamEvent.CoverReleased,prev,route);
                if(next>=0)TeamDecision?.Invoke(TeamEvent.CoverAssigned,next,route);
            }
            escorts[team]=TickIndex<roleOpeningTicks?OpeningEscort(team,r):-1;
        }
        public (int Owner,int Guard,bool Uncovered) LocalLaneDuty(int route)
        {
            if(!TeamPlay||(uint)route>=3)return(-1,-1,false);
            var duty=duties[LocalTeam,route];
            int guard=duty.Requested&&!Away(duty.Guard)?duty.Guard:-1;
            return(Owner(LocalTeam,route),guard,duty.Requested&&guard<0);
        }

        private bool CoverMove(int i,int team,TacticsRules r,out Vector2 move)
        {
            move=default;
            for(int route=0;route<3;route++)
            {
                var duty=duties[team,route];
                if(!duty.Requested||duty.Guard!=i)continue;
                var actor=motion.HeroAt(i);
                WalkTicks(i,actor.Position,duty.Intercept,Math.Max(.1f,attacks[i].Range-r.approach_margin),out var next);
                intentions[i]=BotIntent.Defend;
                move=SafeApproach(actor,next-actor.Position,r);return true;
            }
            return false;
        }

        private void PlanVisit(int team,int route,TacticsRules r)
        {
            var duty=duties[team,route];
            int i=duty.Owner;
            ref var v=ref visits[team,route];
            if(duty.Tower<0||i<0||!CanJoin(i,team)||Assigned(team,i)||TickIndex<roamMidTicks||
                orders[team].Includes(i)&&orders[team].Task is TeamTask.Withdraw or TeamTask.Defend or TeamTask.Siege)
            {v=default;return;}
            var actor=motion.HeroAt(i);
            var home=Lanes!.Objectives.BuildingAt(duty.Tower).Position;
            float stop=Lanes.KitBuildingRadius(duty.Tower)+actor.Spec.BodyRadius+r.approach_margin;
            if(v.Out)
            {
                int back=WalkTicks(i,actor.Position,home,stop,out var via);
                bool due=route==0?(long)back+r.exp_margin_ticks>=duty.Deadline:TickIndex>=v.Until;
                if(v.Returning||duty.UnderFire||route==1&&duty.OnOurHalf||due||!VisibleFoe(team,v.Foe)||
                    Away(v.Ally)||DirectThreat(team,v.Ally)!=v.Foe)
                {
                    if(back<=1){v=default;return;}
                    v.Returning=true;v.Next=back==int.MaxValue?home:via;
                    return;
                }
            }
            if(route==1&&duty.OnOurHalf||duty.UnderFire||!v.Out&&(RecentAlliedHeroCombat(team,i)||AtFountain(i)||
                Target(i,attacks[i].Range,out _)>=0))return;
            int best=int.MaxValue;float health=float.PositiveInfinity;
            Visit visit=default;
            for(int j=0;j<PlayerCount;j++)
            {
                if(j==i||Away(j)||motion.HeroAt(j).Spec.Team!=team)continue;
                int foe=DirectThreat(team,j);if(foe<0)continue;
                var ally=motion.HeroAt(j);
                if(route==0&&!NearRiver(ally.Position))continue;
                if(route==0&&duty.Deadline==int.MaxValue&&Vector2.Dot(ally.Position,EconomyCore(team))<0)continue;
                if(Lanes.BotUnderUncoveredTower(team,ally.Position,r.tower_range,r.tower_low_hp_frac))continue;
                int eta=WalkTicks(i,actor.Position,ally.Position,actor.Spec.BodyRadius,out var next);
                if(eta==int.MaxValue||eta>best||route==1&&eta>r.mid_rotation_ticks)continue;
                if(route==0&&!RoomToRotate(eta,WalkTicks(i,ally.Position,home,stop,out _),r.exp_margin_ticks,duty.Deadline))continue;
                float fraction=hp[j]/MaxHealth(j);
                if(eta==best&&fraction>=health)continue;
                visit=new Visit{Out=true,Next=next,Ally=j,Foe=foe,Until=v.Out?v.Until:TickIndex+(uint)r.mid_rotation_ticks};
                best=eta;health=fraction;
            }
            if(visit.Out)v=visit;
            else if(v.Out){v.Returning=true;v.Next=home;}
        }

        private bool VisitMove(int i,int team,TacticsRules r,out Vector2 move)
        {
            move=default;
            if(mapRoles[i] is not (ArenaRole.Exp or ArenaRole.Mid))return false;
            var visit=visits[team,ArenaRoles.Route(mapRoles[i])];
            if(!visit.Out)return false;
            var actor=motion.HeroAt(i);
            if(!visit.Returning&&(!VisibleFoe(team,visit.Foe)||Away(visit.Ally)))return false;
            if(!visit.Returning&&Target(i,attacks[i].Range,out _)>=0)return false;
            intentions[i]=visit.Returning?BotIntent.Defend:BotIntent.Escort;
            move=SafeApproach(actor,StopNear(actor.Position,visit.Next,r.approach_margin),r);
            return true;
        }
    }
}
