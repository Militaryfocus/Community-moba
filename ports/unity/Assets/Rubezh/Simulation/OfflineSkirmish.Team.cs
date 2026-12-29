#nullable enable
using System;
using System.IO;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal enum TeamTask { None, Focus, Intercept, Ambush, Siege, Defend, Withdraw }
        internal enum TeamEvent
        {
            Focus, Intercept, Ambush, Engage, Withdraw, Defend, Siege, LostSight, LostCover,
            LostLeader, Finished, Expired, Replaced, RetreatPing, LostNumbers, HookHit, HookMiss,
            RiverReply, RiverWaiting, RiverHidden, RiverDanger, RiverReserve, RiverStrike,
            RiverBlocked, RiverNoTarget, RiverCooldown, RiverDisabled, CoreHit, Control, Overlap, HookInterrupt, HookPeel, HookFinish, CoverAssigned, CoverReleased
        }
        // Observers run on the bench only. They are never consulted by the decision system.
        internal event Action<int,int>? TeamDamage;
        internal event Action<TeamEvent,int,int>? TeamDecision;
        internal struct TeamOrder
        {
            public TeamTask Task;
            public int Members, Front, Cover, Foe, Structure;
            public Vector2 Point;
            public uint Start, Until;
            public bool Includes(int seat) => (Members & (1 << seat)) != 0;
        }
        private readonly TeamOrder[] orders = new TeamOrder[2];
        private struct FollowUp
        {
            public int Opener,Target;
            public uint Until;
        }
        private FollowUp[] follow = Array.Empty<FollowUp>();
        private void ConfirmControl(int source,int target,uint prior)
        {
            if(source<0)return;
            TeamDecision?.Invoke(prior>TickIndex ? TeamEvent.Overlap : TeamEvent.Control,source,target);
            if(!TeamPlay||hp[source]<=0f||hp[target]<=0f)return;
            int side=motion.HeroAt(source).Spec.Team;
            if(!VisibleFoe(side,target))return;
            var point=motion.HeroAt(target).Position;
            var r=tactics!;
            if(Lanes!.BotUnderUncoveredTower(side,point,r.tower_range,r.tower_low_hp_frac)&&
                hp[target]>MaxHealth(target)*r.dive_finish_hp_frac)return;
            for(int i=0;i<hp.Length;i++)
            {
                if(i==source||!CanJoin(i,side)||!CanFollowNow(i,target))continue;
                if(follow[i].Until>TickIndex && follow[i].Target!=target)continue;
                if(orders[side].Includes(i) && orders[side].Task is TeamTask.Withdraw or TeamTask.Defend or TeamTask.Siege)continue;
                follow[i]=new FollowUp{Opener=source,Target=target,Until=TickIndex+2*MatchMotion.TickRate};
            }
        }
        private bool Following(int seat)
        {
            if(!TeamPlay||follow[seat].Until<=TickIndex)return false;
            var task=follow[seat];
            int team=motion.HeroAt(seat).Spec.Team;
            if(hp[seat]<=0f || hp[task.Opener]<=0f || recall?.Active(task.Opener)==true || !VisibleFoe(team,task.Target) ||
               IsControlled(seat)||TickIndex<retreatUntil[seat]||recovering[seat]||
               Vector2.DistanceSquared(motion.HeroAt(seat).Position,motion.HeroAt(task.Target).Position)>
                    tacticalEngageRange*tacticalEngageRange)
            {
                follow[seat]=default;return false;
            }
            return true;
        }
        // Opponents only learn of a committed ultimate when the caster was in sight.
        // Leave the active field alone, then exploit the short recovery together.
        private readonly uint[] counterFrom;
        internal bool CanCounterUltimate(int team,int foe) =>
            TeamPlay && VisibleFoe(team,foe) && counterFrom[foe]!=0 &&
            TickIndex>=counterFrom[foe] && TickIndex-counterFrom[foe]<3*MatchMotion.TickRate &&
            !KitCasting(foe,TickIndex);

        private readonly uint[] nextAmbush = new uint[2];
        private uint[] retreatUntil = Array.Empty<uint>();
        private bool TeamPlay => tactics?.team_plans == true && tactics.map_tactical_roles &&
            Lanes?.HasThreeRoutes == true && UsesTeamVision && mapRoles.Length == hp.Length;
        internal TeamOrder CurrentOrder(int team) => orders[team];

        private static void ValidateTeamRules(TacticsRules r)
        {
            if (!r.team_plans) return;
            if (!(r.team_step_ticks >= 1 && r.team_step_ticks <= MatchMotion.TickRate &&
                r.team_hold_ticks >= r.team_step_ticks && r.team_hold_ticks <= 120 &&
                r.team_fallback_ticks >= r.team_step_ticks && r.team_fallback_ticks <= 180 &&
                r.team_ambush_ticks >= r.team_step_ticks && r.team_ambush_ticks <= 180 &&
                r.team_focus_radius > 0f && r.team_focus_radius <= 18f &&
                r.team_peel_radius > 0f && r.team_peel_radius <= r.team_focus_radius &&
                r.team_follow_weight >= 0f && r.team_follow_weight <= 10f &&
                r.team_peel_weight >= 0f && r.team_peel_weight <= 10f &&
                r.team_reserve_sec >= 0f && r.team_reserve_sec <= 2f &&
                r.exp_margin_ticks>=0 && r.mid_rotation_ticks>0 && r.camp_memory_ticks>0 &&
                r.roam_extension_ticks>=0 && r.chase_limit_ticks>0 && r.rally_duration_ticks>0 &&
                r.rally_cooldown_ticks>=0 && r.rally_warning_ticks>0 && r.rally_warning_radius>0 && r.rally_vote_ticks>0))
                throw new ArgumentException("Invalid team tactics.", nameof(r));
        }
        private void WriteTeamPlan(BinaryWriter w)
        {
            if (!TeamPlay) return;
            if(rallyLog.Count>0)
            {
                w.Write(rallyLog.Count);
                for(int team=0;team<2;team++)
                {
                    var state=rallies[team];
                    w.Write(state.Key);w.Write(state.Accepted);w.Write(state.Busy);w.Write(state.Votes);
                    w.Write(state.Opened);w.Write(state.Expires);w.Write(state.Point.X);w.Write(state.Point.Y);
                    w.Write(nextRally[team]);
                }
                foreach(var warning in warnings)w.Write(warning);
            }
            for (int team=0; team<2; ++team)
            {
                var o=orders[team];
                w.Write((int)o.Task); w.Write(o.Members); w.Write(o.Front); w.Write(o.Cover);
                w.Write(o.Foe); w.Write(o.Structure); w.Write(o.Point.X); w.Write(o.Point.Y);
                w.Write(o.Start); w.Write(o.Until); w.Write(nextAmbush[team]);
            }
            for (int i=0; i<hp.Length; ++i)
            {
                w.Write(counterFrom[i]); w.Write(follow[i].Opener);w.Write(follow[i].Target);w.Write(follow[i].Until);
                w.Write(retreatUntil[i]); w.Write(recovering[i]); w.Write((int)intentions[i]);
                w.Write(breakUntil[i]); w.Write(lastThreat[i]);
                if (i<openingReleased.Length) w.Write(openingReleased[i]);
            }
        }

        private bool CanJoin(int i, int team) => motion.HeroAt(i).Spec.Team == team &&
            hp[i] > 0f && !IsControlled(i) && !recovering[i] && TickIndex >= retreatUntil[i] &&
            TickIndex >= blockActionUntil[i] && recall?.Active(i)!=true &&
            hp[i] >= MaxHealth(i)*tactics!.retreat_hp_frac && TickIndex >= breakUntil[i];
        private bool VisibleFoe(int team,int j) => j>=0 && hp[j]>0f &&
            motion.HeroAt(j).Spec.Team!=team && CanSeeHero(team,j);
        private bool CanJoinGuardian(int i,int team,Vector2 point,TacticsRules r)
        {
            if (orders[team].Task==TeamTask.Siege||
                orders[team].Task==TeamTask.Defend&&(baseGuard[team]<0||baseGuard[team]==i))return false;
            // The first two participants must be allowed to leave their lanes.
            // Requiring them to be inside the pit *before* rallying creates a deadlock.
            if (TickIndex<retreatUntil[i] || AtFountain(i) && hp[i]<MaxHealth(i)*r.return_hp_frac)return false;
            int healthy=0;
            for(int j=0;j<hp.Length;j++)
            {
                var h=motion.HeroAt(j);
                if (j!=baseGuard[team]&&h.Spec.Team==team && hp[j]>=MaxHealth(j)*r.objective_min_hp_frac &&
                    (Vector2.DistanceSquared(point,h.Position)<=(r.defend_dist+r.strazh_foe_clear_dist)*(r.defend_dist+r.strazh_foe_clear_dist)
                     || !IsControlled(j)) &&
                    recall?.Active(j)!=true) healthy++;
            }
            return healthy>=Math.Max(2,r.strazh_min_allies-1);
        }

        // All decisions use pre-movement positions, public structures, allied readiness and
        // visible opponents. Neither planner reads the other planner's pending decision.
        private void PlanBothSides()
        {
            for(int i=0;i<hp.Length;i++)
                if(follow[i].Until!=0&&!Following(i))follow[i]=default;
            var rules=tactics!;
            bool poll=TickIndex%(uint)rules.team_step_ticks==0;
            if(poll)
                for(int team=0;team<2;team++)UpdateLaneDuties(team,rules);
            var blue=PlanSide(0,orders[0],tactics!);
            var red=PlanSide(1,orders[1],tactics!);
            Publish(0,blue);
            Publish(1,red);
            for(int team=0;team<2;team++)
            {
                var order=orders[team];
                baseGuard[team]=order.Task==TeamTask.Defend&&Lanes!.Objectives.BuildingAt(order.Structure).IsCore?order.Front:-1;
                PlanRiver(team,rules);
                if(poll)
                {
                    PlanVisit(team,0,rules);
                    PlanVisit(team,1,rules);
                }
            }
        }
        private void Publish(int team,TeamOrder order)
        {
            var prior=orders[team];
            if (prior.Task==order.Task && prior.Foe==order.Foe && prior.Structure==order.Structure &&
                prior.Front==order.Front && prior.Members==order.Members && prior.Cover==order.Cover)
            {
                if (prior.Until>TickIndex) {order.Start=prior.Start; order.Until=prior.Until;}
            }
            else if(order.Task!=TeamTask.None)
            {
                TeamDecision?.Invoke(order.Task switch {
                    TeamTask.Ambush=>TeamEvent.Ambush,TeamTask.Intercept=>TeamEvent.Intercept,
                    TeamTask.Siege=>TeamEvent.Siege,TeamTask.Defend=>TeamEvent.Defend,
                    TeamTask.Withdraw=>TeamEvent.Withdraw,
                    _=>prior.Task==TeamTask.Ambush ? TeamEvent.Engage : TeamEvent.Focus
                },order.Front,order.Foe>=0 ? order.Foe : order.Structure);
            }
            orders[team]=order;
        }
        private TeamOrder Cancel(int team,TeamOrder old,TeamEvent why,bool retreat)
        {
            TeamDecision?.Invoke(why,old.Front,old.Foe>=0?old.Foe:old.Structure);
            if(old.Task==TeamTask.Ambush) nextAmbush[team]=TickIndex+(uint)tactics!.team_ambush_ticks;
            if(!retreat) return default;
            old.Task=TeamTask.Withdraw;
            old.Start=TickIndex; old.Until=TickIndex+(uint)tactics!.team_fallback_ticks;
            old.Foe=-1; old.Structure=-1;
            return old;
        }
        private TeamOrder PlanSide(int team,TeamOrder old,TacticsRules r)
        {
            bool poll=TickIndex%(uint)r.team_step_ticks==0;
            if(old.Task!=TeamTask.None)
            {
                // A failed order can return early. Recheck direct danger first,
                // even if the old pursuit loses sight on this very poll.
                if(poll)
                    for(int b=0;b<Lanes!.Objectives.BuildingCount;b++)
                    {
                        var own=Lanes.Objectives.BuildingAt(b);
                        if(own.Team==team&&own.IsCore&&own.Health>0&&!Lanes.Objectives.IsProtected(b)&&
                            TryDefense(team,b,own,r,out var urgentDefense))
                        {
                            if(own.Health<=own.MaxHealth*.25f)return urgentDefense;
                            // Re-evaluate the finish/defend race below. A stale
                            // order must neither delay defense nor veto a kill.
                            old=default;
                            break;
                        }
                    }
            }
            if(old.Task!=TeamTask.None)
            {
                if(old.Task==TeamTask.Withdraw && TickIndex<old.Until)
                    return poll&&regroupBefore[team]>TickIndex?RescueAfterLoss(team,old,r):old;
                if(old.Task==TeamTask.Withdraw) old=default;
                else if(hp[old.Front]<=0f || recall?.Active(old.Front)==true)
                    return LostInitiator(team,old,r);
                else if(old.Foe>=0 && !VisibleFoe(team,old.Foe))
                {
                    bool defeated=hp[old.Foe]<=0f;
                    if(!defeated) return Cancel(team,old,TeamEvent.LostSight,old.Task==TeamTask.Ambush);
                    old=Cancel(team,old,TeamEvent.Finished,false);
                    poll=true;
                }
                else if(old.Task==TeamTask.Siege)
                {
                    var b=Lanes!.Objectives.BuildingAt(old.Structure);
                    if (b.Health<=0f) {old=Cancel(team,old,TeamEvent.Finished,false);poll=true;}
                    else if (!Lanes.BotHasTowerCover(team,b.Position,r.tower_range))
                        return Cancel(team,old,TeamEvent.LostCover,true);
                }
                else if(old.Task==TeamTask.Ambush)
                {
                    if(TickIndex>=old.Until) return Cancel(team,old,TeamEvent.Expired,false);
                    if(old.Cover<0 || !CanJoin(old.Cover,team))return Cancel(team,old,TeamEvent.LostLeader,true);
                    var front=motion.HeroAt(old.Front);
                    if(InBrush(old.Front)||Vector2.Distance(front.Position,motion.HeroAt(old.Foe).Position)
                        <=attacks[old.Front].Range+1.5f || RecentAlliedHeroCombat(team,old.Front))
                    {
                        nextAmbush[team]=TickIndex+(uint)r.team_ambush_ticks;
                        old.Task=TeamTask.Focus; old.Start=TickIndex;old.Until=TickIndex+(uint)r.team_hold_ticks;
                        old.Point=motion.HeroAt(old.Foe).Position;
                        return old;
                    }
                    if(!poll)return old;
                    if(Squad(team) && !SafeFlank(old.Front,old.Point,r))
                        return Cancel(team,old,TeamEvent.LostNumbers,true);
                    var counts=LocalTacticalCounts(old.Front,r.tactical_group_radius);
                    if(counts.VisibleEnemies>counts.Allies)return Cancel(team,old,TeamEvent.LostNumbers,true);
                    return old;
                }
            }
            if(!poll) return old;
            // Keep a single responder at an open base. Finish instead when the hostile
            // core can fall this volley and our own base is not in the same danger.
            TeamOrder defense=default, siege=default;
            float bestSiege=float.PositiveInfinity;
            bool finish=false,urgent=false,unopposed=false;
            for(int b=0;b<Lanes!.Objectives.BuildingCount;b++)
            {
                var target=Lanes.Objectives.BuildingAt(b);
                if(target.Health<=0f||Lanes.Objectives.IsProtected(b))continue;
                if(target.Team==team)
                {
                    if(!target.IsCore && !(r.team_guard_gold && TickIndex>roamMidTicks &&
                        target.Route==ArenaRoles.Route(ArenaRole.Gold)))continue;
                    if(!target.IsCore&&(defense.Task!=TeamTask.None||HasLaneGuard(team,target.Route)))continue;
                    if(TryDefense(team,b,target,r,out var guard))
                    {
                        defense=guard;
                        urgent=target.IsCore && target.Health<=target.MaxHealth*.25f;
                    }
                    continue;
                }
                if(!target.IsCore && (TickIndex<roleOpeningTicks || PublicAliveCount(team)<=PublicAliveCount(1-team))) continue;
                if(!Lanes.BotHasTowerCover(team,target.Position,r.tower_range))continue;
                int front=-1, mask=0, attackers=0, opponents=0;
                float closest=float.PositiveInfinity, volley=0f;
                for(int i=0;i<hp.Length;i++)
                {
                    var actor=motion.HeroAt(i);
                    if(actor.Spec.Team!=team)
                    {
                        if(VisibleFoe(team,i)&&Vector2.DistanceSquared(actor.Position,target.Position)<=r.tower_range*r.tower_range)opponents++;
                        continue;
                    }
                    if(!CanJoin(i,team)||Assigned(team,i)||hp[i]<MaxHealth(i)*r.objective_min_hp_frac)continue;
                    float gap=Vector2.Distance(actor.Position,target.Position);
                    if(gap>r.team_focus_radius+(target.IsCore?r.lane_join_dist:0f))continue;
                    if(!target.IsCore && gap>r.tower_range && !motion.ClearSight(actor.Position,target.Position))continue;
                    mask|=1<<i;attackers++;
                    if(gap<=attacks[i].Range+Lanes.KitBuildingRadius(b) && cooldown[i]<=.2)
                        volley+=BasicPreview(i);
                    if(gap<closest){closest=gap;front=i;}
                }
                if(front<0||(!target.IsCore&&attackers<2)||attackers<opponents)continue;
                float score=closest+opponents*r.team_follow_weight-attackers-(target.IsCore?r.defend_dist:0f);
                if(score>=bestSiege)continue;
                bestSiege=score;
                finish=target.IsCore&&volley>=target.Health;
                unopposed=opponents==0 && !target.IsCore;
                siege=NewOrder(TeamTask.Siege,front,-1,mask,target.Position,b);
            }
            if(defense.Task!=TeamTask.None&&Lanes.Objectives.BuildingAt(defense.Structure).IsCore&&(!finish||urgent))return defense;
            if(siege.Task==TeamTask.Siege&&Lanes.Objectives.BuildingAt(siege.Structure).IsCore)return siege;
            var fight=PickFight(team,old,r,out bool focusChanged,out bool ambushChanged);
            if(fight.Task!=TeamTask.Intercept)
            {
                if(defense.Task!=TeamTask.None)return defense;
                // A covered pair can convert a recent kill without chasing a survivor.
                if(unopposed && fight.Task!=TeamTask.Withdraw)
                    for(int i=0;i<hp.Length;i++)
                        if(hp[i]<=0f && motion.HeroAt(i).Spec.Team!=team &&
                           TickIndex-deathTick[i]<=6*MatchMotion.TickRate)return siege;
                if(fight.Task==TeamTask.None)return siege;
            }
            // Count only decisions that survived the defense and siege priorities.
            if(focusChanged)RecordCombatChoice(fight.Front,3);
            if(ambushChanged)RecordCombatChoice(fight.Front,2);
            return fight;
        }

        private TeamOrder NewOrder(TeamTask task,int front,int foe,int members,Vector2 p,int structure=-1,int cover=-1)
            => new TeamOrder { Task=task,Front=front,Cover=cover,Foe=foe,Members=members,Point=p,Structure=structure,
                Start=TickIndex,Until=TickIndex+(uint)(task==TeamTask.Ambush?tactics!.team_ambush_ticks:tactics!.team_hold_ticks) };

        private bool TryDefense(int team,int b,LaneObjectives.Building target,TacticsRules r,out TeamOrder order)
        {
            order=default;
            float distance=float.PositiveInfinity,dps=0f,waveArrival=float.PositiveInfinity;
            Vector2 point=target.Position;
            int enemy=-1;
            for(int i=0;i<hp.Length;i++)
            {
                var h=motion.HeroAt(i);
                if(h.Spec.Team==team)
                {
                    if(!target.IsCore && hp[i]>=MaxHealth(i)*r.retreat_hp_frac &&
                        Vector2.DistanceSquared(target.Position,h.Position)<=r.tower_range*r.tower_range) return false;
                    continue;
                }
                if(!VisibleFoe(team,i))continue;
                float gap=Vector2.Distance(target.Position,h.Position);
                if(gap>r.team_focus_radius)continue;
                if(gap<distance){distance=gap;enemy=i;point=h.Position;}
                dps+=SustainedBasicDps(i);
                waveArrival=0f;
            }
            for(int i=0;i<Lanes!.Creeps.Count;i++)
            {
                var c=Lanes.Creeps[i];
                if(c.Health<=0f||c.Team==team||c.IsSummon||(!target.IsCore&&c.Route!=target.Route))continue;
                float gap=Vector2.Distance(c.Position,target.Position);
                if(gap>r.team_focus_radius||!CanSeePoint(team,c.Position,c.BodyRadius))continue;
                if(gap<distance){distance=gap;point=c.Position;}
                dps+=Lanes.PredictedTowerDps(c);
                waveArrival=Math.Min(waveArrival,Math.Max(0f,gap-c.AttackRange)/Math.Max(.1f,c.MoveSpeed));
            }
            if(float.IsPositiveInfinity(distance))return false;
            float best=float.PositiveInfinity;
            int selected=-1;
            float deadline=waveArrival+target.Health/Math.Max(dps,1f);
            for(int i=0;i<hp.Length;i++)
            {
                if(!CanJoin(i,team))continue;
                if(!target.IsCore && (Assigned(team,i)||mapRoles[i]!=ArenaRole.Roam &&
                   (mapRoles[i]!=ArenaRole.Jungle||TickIndex<roleOpeningTicks))) continue;
                var h=motion.HeroAt(i);
                float gap=Vector2.Distance(h.Position,point);
                float eta=Math.Max(0f,gap-attacks[i].Range)/Math.Max(.1f,h.Spec.MoveSpeed);
                if(!target.IsCore&&(gap>r.defend_dist||eta>deadline||RecentAlliedHeroCombat(team,i)))continue;
                if(target.IsCore)
                {
                    int ticks=WalkTicks(i,h.Position,point,attacks[i].Range,out _);
                    // Long-distance defenders may require several detours. Prefer verified routes.
                    eta=ticks==int.MaxValue?eta+r.defend_dist:ticks/(float)MatchMotion.TickRate;
                }
                if(eta>=best)continue;
                selected=i;best=eta;
            }
            if(selected<0)return false;
            order=NewOrder(TeamTask.Defend,selected,enemy,1<<selected,point,b);
            return true;
        }

        // A shared target requires two actual participants. A lone laner keeps local control.
        // Only OfflineBench supplies the implementation. Unity erases the call.
        partial void ScreenFight(int team,int front,int guard,int foe,int threats,int ready,
            TacticsRules rules,ref bool unsafeEntry,ref float score);

        private TeamOrder PickFight(int team,TeamOrder old,TacticsRules r,out bool focusChanged,out bool ambushChanged)
        {
            focusChanged=ambushChanged=false;
            TeamOrder winner=default;
            float best=float.PositiveInfinity;
            float normalBest=float.PositiveInfinity;
            int normalTarget=-1;
            int gold=AllyAtRole(-1,team,ArenaRole.Gold);
            int mid=AllyAtRole(-1,team,ArenaRole.Mid);
            for(int j=0;j<hp.Length;j++)
            {
                if(!VisibleFoe(team,j))continue;
                var foe=motion.HeroAt(j);
                int guard=-1;
                if(r.team_guard_gold)
                {
                    if(gold>=0 && hp[gold]>0f &&
                       Vector2.DistanceSquared(foe.Position,motion.HeroAt(gold).Position)<=r.team_peel_radius*r.team_peel_radius &&
                       (KitCasting(j,TickIndex)||RecentAlliedHeroCombat(team,gold) ||
                        Vector2.Distance(foe.Position,motion.HeroAt(gold).Position)<=attacks[j].Range+foe.Spec.BodyRadius))
                        guard=gold;
                    else if(mid>=0 && hp[mid]>0f && (KitCasting(mid,TickIndex)||hp[mid]<.55f*MaxHealth(mid)) &&
                        Vector2.DistanceSquared(foe.Position,motion.HeroAt(mid).Position)<=Math.Min(9f,r.team_peel_radius*r.team_peel_radius))
                        guard=mid;
                }
                if(Squad(team) && r.team_guard_gold && mid>=0 && hp[mid]>0f &&
                   Vector2.DistanceSquared(foe.Position,motion.HeroAt(mid).Position)<=r.team_peel_radius*r.team_peel_radius &&
                   CanThreaten(j,mid) && (KitCasting(mid,TickIndex)||hp[mid]<MaxHealth(mid)*r.return_hp_frac) &&
                   (guard<0 || !CanThreaten(j,guard) || hp[mid]/MaxHealth(mid)<hp[guard]/MaxHealth(guard)))
                    guard=mid;
                bool peel=guard>=0;
                bool dive=Lanes!.BotUnderUncoveredTower(team,foe.Position,r.tower_range,r.tower_low_hp_frac);
                if(dive && hp[j]/MaxHealth(j)>r.dive_finish_hp_frac)continue;
                int front=-1,cover=-1,members=0,count=0,ready=0;
                float nearest=float.PositiveInfinity,firstHit=float.PositiveInfinity,pressure=0f;
                for(int i=0;i<hp.Length;i++)
                {
                    if(!CanJoin(i,team)||Assigned(team,i))continue;
                    var actor=motion.HeroAt(i);
                    float gap=Vector2.Distance(actor.Position,foe.Position);
                    if(gap>r.team_focus_radius||!motion.ClearSight(actor.Position,foe.Position))continue;
                    float eta=Math.Max((float)cooldown[i],Math.Max(0f,gap-attacks[i].Range-foe.Spec.BodyRadius)/
                        Math.Max(.1f,actor.Spec.MoveSpeed));
                    if(eta>0f && CanFollowNow(i,j))eta=0f;
                    else if(eta>0f && gap>attacks[i].Range+foe.Spec.BodyRadius)
                    {
                        if(rosterKits.Length>i && rosterKits[i].Rooted>TickIndex)continue;
                        float step=gap-attacks[i].Range-foe.Spec.BodyRadius;
                        if(Vector2.Distance(actor.Position,motion.ForceOtherBody(actor.Position,
                            foe.Position-actor.Position,step,actor.Spec.BodyRadius))+.002f<step)continue;
                    }
                    if(KitCasting(i,TickIndex)||KitTaunter(i,TickIndex)>=0)continue;
                    if(eta<=2f)
                    {
                        // Compare candidates against the same attackers, not
                        // against the candidate's own maximum HP. A wounded
                        // tank can still absorb an entire volley.
                        pressure+=EffectiveDurability(i,j)/MaxHealth(i);
                        ready++;
                    }
                    firstHit=Math.Min(firstHit,eta);
                    members|=1<<i;count++;
                    if(i==guard)continue;
                    float rank=gap+(eta>2f?r.team_follow_weight:0f)+(mapRoles[i] is ArenaRole.Mid or ArenaRole.Gold?r.team_follow_weight:0f);
                    if(rank<nearest) {nearest=rank;front=i;}
                }
                if(front<0||ready==0||(!peel&&(count<2||ready<2)))continue;
                if(peel)members=(1<<front)|(CanJoin(guard,team)?1<<guard:0);
                var local=TacticalCountsAt(front,foe.Position,r.tactical_group_radius);
                if(local.VisibleEnemies>=local.Allies+r.outnumbered_margin ||
                   (!peel && local.VisibleEnemies>ready && ready<2))
                {
                    if(old.Task==TeamTask.Focus && j==old.Foe) return Cancel(team,old,TeamEvent.LostNumbers,true);
                    continue;
                }
                float score=firstHit+pressure/ready*r.focus_hp_weight-ready*r.team_follow_weight;
                if(peel)score-=r.team_peel_weight;
                else if(ready>=2 && CanCounterUltimate(team,j))score-=r.team_follow_weight;
                if(old.Task!=TeamTask.None&&old.Foe==j&&TickIndex<old.Until)score-=r.focus_reach_bonus;
                if(TickIndex<blockActionUntil[j]||KitTaunter(j,TickIndex)>=0)score-=r.team_follow_weight;
                if(score<normalBest){normalBest=score;normalTarget=j;}
                if(HasCombatModel(front))
                {
                    // Re-rank only legal targets. Reward protecting an ally or
                    // bringing several ready attackers to a local advantage.
                    float lead=Math.Clamp((ready-local.VisibleEnemies)*.5f,-1f,1f);
                    float help=LearnedCombat(front,3,peel?1f:-hp[j]/MaxHealth(j),lead);
                    score-=r.team_follow_weight*help*(peel?1f:.75f*lead);
                }
                bool unsafeEntry=false;
                if(Squad(team)) SquadPriority(team,front,guard,j,local.VisibleEnemies,ready,r,ref unsafeEntry,ref score);
                ScreenFight(team,front,guard,j,local.VisibleEnemies,ready,r,ref unsafeEntry,ref score);
                if(unsafeEntry)
                {
                    if(old.Task==TeamTask.Focus && j==old.Foe) return Cancel(team,old,TeamEvent.LostNumbers,true);
                    continue;
                }
                if(score>=best)continue;
                best=score;
                // The second participant must be close enough to act with the
                // initiator. Roster order is unrelated to tactical readiness.
                float supportEta=float.PositiveInfinity;
                for(int i=0;i<hp.Length;i++)
                {
                    if(i==front||(members&(1<<i))==0||KitCasting(i,TickIndex))continue;
                    var ally=motion.HeroAt(i);
                    float gap=Vector2.Distance(ally.Position,foe.Position);
                    float eta=Math.Max((float)cooldown[i],Math.Max(0f,gap-attacks[i].Range-foe.Spec.BodyRadius)/
                        Math.Max(.1f,ally.Spec.MoveSpeed));
                    if(eta>0f && CanFollowNow(i,j))eta=0f;
                    if(eta<supportEta&&eta<=2f){cover=i;supportEta=eta;}
                }
                winner=NewOrder(peel?TeamTask.Intercept:TeamTask.Focus,front,j,members,foe.Position,cover:cover);
            }
            focusChanged=winner.Task!=TeamTask.None && winner.Foe!=normalTarget;
            if(winner.Task==TeamTask.Focus && winner.Cover>=0 && !CanCounterUltimate(team,winner.Foe) && TickIndex>=nextAmbush[team] &&
               !RecentAlliedHeroCombat(team,winner.Front) && !RecentAlliedHeroCombat(team,winner.Cover))
            {
                int scout=winner.Front;
                float maximum=MaxHealth(scout);
                Vector2? normal=hp[scout]>.65f*maximum ? AmbushApproach(scout,winner.Foe,r) : null;
                var spot=normal;
                if(HasCombatModel(scout) && hp[scout]>.55f*maximum &&
                   mapRoles[scout] is ArenaRole.Jungle or ArenaRole.Roam)
                {
                    float cover=2f*hp[winner.Cover]/MaxHealth(winner.Cover)-1f;
                    float victim=2f*hp[winner.Foe]/MaxHealth(winner.Foe)-1f;
                    float bias=LearnedCombat(scout,2,cover,victim);
                    // Never expand a flank into a visible numbers disadvantage.
                    var nearby=TacticalCountsAt(scout,winner.Point,r.tactical_group_radius);
                    if(nearby.VisibleEnemies>nearby.Allies)bias=Math.Min(0f,bias);
                    if(bias!=0f)
                    {
                        spot=hp[scout]>(.65f-.1f*bias)*maximum ? AmbushApproach(scout,winner.Foe,r,bias) : null;
                        ambushChanged=normal!=spot;
                    }
                }
                if(spot.HasValue)
                    return NewOrder(TeamTask.Ambush,scout,winner.Foe,
                        (1<<scout)|(1<<winner.Cover),spot.Value,cover:winner.Cover);
            }
            return winner;
        }
        private int SharedFoe(int i,float reach,bool edge,out float distance)
        {
            distance=float.PositiveInfinity;
            if(!TeamPlay||IsControlled(i)) return -1;
            var actor=motion.HeroAt(i);
            var order=orders[actor.Spec.Team];
            int choice=order.Includes(i) && order.Task is TeamTask.Intercept or TeamTask.Focus or TeamTask.Defend
                ? order.Foe : -1;
            for(int k=0;k<hookPulls.Count;k++)
            {
                var h=hookPulls[k];
                if(h.End>TickIndex && hp[h.Owner]>0 && motion.HeroAt(h.Owner).Spec.Team==actor.Spec.Team &&
                    VisibleFoe(actor.Spec.Team,h.Target)&&Vector2.DistanceSquared(actor.Position,motion.HeroAt(h.Owner).Position)
                    <=tactics!.team_focus_radius*tactics.team_focus_radius)
                    {choice=h.Target;break;}
            }
            if(Following(i))choice=follow[i].Target;
            if(!VisibleFoe(actor.Spec.Team,choice))return -1;
            var victim=motion.HeroAt(choice);
            float gap=Math.Max(0f,Vector2.Distance(actor.Position,victim.Position)-(edge?victim.Spec.BodyRadius:0f));
            if(gap>reach||!motion.ClearSight(actor.Position,victim.Position))return -1;
            distance=gap;
            return choice;
        }
        private bool ExecuteTeamOrder(int i,TacticsRules r,int foe,out Vector2 move)
        {
            move=Vector2.Zero;
            var actor=motion.HeroAt(i);int team=actor.Spec.Team;
            var order=orders[team];
            if(Following(i) && foe==follow[i].Target && (!order.Includes(i) ||
                order.Task is TeamTask.Focus or TeamTask.Ambush or TeamTask.Intercept))
            {
                var target=motion.HeroAt(foe);
                if(!Lanes!.BotUnderUncoveredTower(team,target.Position,r.tower_range,r.tower_low_hp_frac) ||
                    hp[foe]<=MaxHealth(foe)*r.dive_finish_hp_frac)
                {
                    intentions[i]=BotIntent.Fight;
                    move=SafeApproach(actor,StopNear(actor.Position,target.Position,
                        Math.Max(.1f,attacks[i].Range+target.Spec.BodyRadius-r.approach_margin)),r);
                    return true;
                }
            }
            if(!order.Includes(i))return false;
            var pos=actor.Position;
            switch(order.Task)
            {
                case TeamTask.Withdraw:
                {
                    var home=recallData?.Fountain(team)??EconomyCore(team);
                    // A healthy screen can strike while falling back, without chasing.
                    bool screen=foe>=0 && i==order.Front && economyRoles?[i]=="tank" &&
                        hp[i]>MaxHealth(i)*r.objective_min_hp_frac &&
                        Vector2.Distance(pos,motion.HeroAt(foe).Position)<=attacks[i].Range;
                    intentions[i]=screen?BotIntent.Fight:BotIntent.Retreat;
                    move=SafeApproach(actor,StopNear(pos,home,r.fountain_stop_dist),r);
                    return true;
                }
                case TeamTask.Defend:
                    if(foe>=0 && Vector2.DistanceSquared(pos,motion.HeroAt(foe).Position)<=attacks[i].Range*attacks[i].Range)
                        return false;
                    intentions[i]=BotIntent.Defend;
                    move=SafeApproach(actor,StopNear(pos,order.Point,Math.Max(.1f,attacks[i].Range-r.approach_margin)),r);
                    return true;
                case TeamTask.Siege:
                {
                    var target=Lanes!.Objectives.BuildingAt(order.Structure);
                    if(target.Health<=0f||Lanes.Objectives.IsProtected(order.Structure)||
                       !Lanes.BotHasTowerCover(team,target.Position,r.tower_range))return false;
                    if(!target.IsCore&&i==order.Front&&foe>=0&&order.Members!=(1<<i)&&
                       Vector2.DistanceSquared(pos,motion.HeroAt(foe).Position)<=attacks[i].Range*attacks[i].Range)
                        return false;
                    intentions[i]=BotIntent.Siege;
                    siegeTargets[i]=order.Structure;
                    move=SafeApproach(actor,StopNear(pos,target.Position,
                        Math.Max(.1f,attacks[i].Range+Lanes.KitBuildingRadius(order.Structure)-r.approach_margin)),r);
                    return true;
                }
                case TeamTask.Ambush:
                    if(!VisibleFoe(team,order.Foe))return false;
                    intentions[i]=BotIntent.Ambush;
                    move=SafeApproach(actor,StopNear(pos,order.Point,i==order.Front?actor.Spec.BodyRadius:roamFollow),r);
                    return true;
                // Focus redirects the local decision, without pulling a jungler
                // off a live objective or canceling an already covered push.
                case TeamTask.Focus: return false;
                case TeamTask.Intercept:
                {
                    if(foe!=order.Foe||!VisibleFoe(team,foe))return false;
                    var victim=motion.HeroAt(foe);
                    if(Lanes!.BotUnderUncoveredTower(team,victim.Position,r.tower_range,r.tower_low_hp_frac)&&
                        hp[foe]>MaxHealth(foe)*r.dive_finish_hp_frac)return false;
                    intentions[i]=BotIntent.Fight;
                    if(order.Task==TeamTask.Intercept && i!=order.Front)
                    {
                        Vector2 away=pos-victim.Position;
                        Vector2 guard=motion.HeroAt(order.Front).Position-pos;
                        move=SafeApproach(actor,away+guard*.6f,r);
                    }
                    else move=SafeApproach(actor,StopNear(pos,victim.Position,
                        Math.Max(.1f,attacks[i].Range+victim.Spec.BodyRadius-r.approach_margin)),r);
                    return true;
                }
            }
            return false;
        }

        // Successful attack paths return to the single combat/cooldown settlement in Advance.
        private bool TryResolveBotAttack(int i,MatchMotion.HeroState actor,float reach,float amount,out int foe)
        {
            foe=-1;
            var intent=Intent(i);
            int team=actor.Spec.Team;
            if(intent==BotIntent.River && TeamPlay)
            {
                var r=tactics!;
                var spirit=Neutrals?.Spirit;
                bool live=spirit is {Alive:true} && CanSeePoint(team,spirit.Position,spirit.Radius);
                if(!live)spirit=null;
                objectiveTargets[i]=spirit;
                int threat=PreferredFoe(i,reach);
                bool secure=live && (riverPairs[team].Live?riverPairs[team].Execute==i:mapRoles[i]==ArenaRole.Jungle);
                bool finish=live && CanFinishSpirit(i,spirit!,amount);
                bool reserve=secure && finish &&
                    Vector2.Distance(actor.Position,spirit!.Position)-spirit.Radius<=reach+
                    actor.Spec.MoveSpeed*Math.Min(r.team_reserve_sec,attacks[i].Cooldown);
                bool screen=live && (OnScreen(team,i)||!finish&&RiverScreen(i,spirit!.Position,r,out _));
                if(live && !screen && (riverPairs[team].Live||secure||threat<0||mapRoles[i]!=ArenaRole.Roam) && TryTacticalAttack(i,actor,reach,amount))
                {
                    TeamDecision?.Invoke(TeamEvent.RiverStrike,i,-1);
                    return true;
                }
                TeamEvent reason;
                if(threat<0)reason=live?TeamEvent.RiverWaiting:TeamEvent.RiverNoTarget;
                else if(TickIndex<invisibleThrough[i] || IsConcealedByBrush(i))reason=TeamEvent.RiverHidden;
                else if(reserve)reason=TeamEvent.RiverReserve;
                else if(Lanes!.BotUnderUncoveredTower(team,actor.Position,r.tower_range,r.tower_low_hp_frac))
                    reason=TeamEvent.RiverDanger;
                else
                {
                    foe=threat;
                    TeamDecision?.Invoke(TeamEvent.RiverReply,i,foe);
                    return HitBotFoe(i,actor,foe,amount);
                }
                TeamDecision?.Invoke(reason,i,threat);
                return false;
            }
            if(intent==BotIntent.Siege && TeamPlay && Lanes!=null && Lanes.Objectives.BuildingAt(siegeTargets[i]).IsCore)
            {
                int index=siegeTargets[i];
                var b=Lanes.Objectives.BuildingAt(index);
                if(b.Team==team||b.Health<=0f||Lanes.Objectives.IsProtected(index)||
                   !Lanes.BotHasTowerCover(team,b.Position,tactics!.tower_range)||
                   Vector2.Distance(actor.Position,b.Position)-Lanes.KitBuildingRadius(index)>reach||
                   !Lanes.KitHitBuilding(index,team,amount,TickIndex,i,this))return false;
                FaceContact(i,b.Position);
                TeamDecision?.Invoke(TeamEvent.CoreHit,i,index);
                return true;
            }
            if(intent is BotIntent.River or BotIntent.Camp or BotIntent.Guardian or BotIntent.Siege)
            {
                bool hit=TryTacticalAttack(i,actor,reach,amount);
                if(intent==BotIntent.River && TeamDecision!=null)
                {
                    int threat=Target(i,reach,out _);
                    TeamDecision.Invoke(hit?TeamEvent.RiverStrike:threat>=0?TeamEvent.RiverBlocked:TeamEvent.RiverNoTarget,i,threat);
                }
                return hit;
            }
            var wave = GoldWaveAction(i, reach, out var creep);
            if (wave != WaveAction.Normal && creep != null)
            {
                if (wave == WaveAction.Hold && creep.Health > Lanes!.ExpectedCreepDamage(creep, amount, this))
                    return false;
                FaceContact(i, creep.Position);
                Lanes!.DamageCreep(creep, amount, i, this);
                return true;
            }
            foe=SharedFoe(i,reach,true,out _);
            if(foe<0)foe=PreferredFoe(i,reach);
            if(foe>=0)return HitBotFoe(i,actor,foe,amount);
            if(UsesTeamVision && TickIndex<invisibleThrough[i] &&
                (TeamPlay || (intent==BotIntent.Fight && Lanes?.HasThreeRoutes==true)))return false;
            return Lanes?.TryHeroAttack(actor,reach,amount,TickIndex,i,this)==true ||
                (baseGuard[team]<0&&TryVisibleGuardianAttack(actor,reach,amount))||
                Neutrals?.TryAutoAttack(this,actor,reach,amount)==true;
        }
        private bool HitBotFoe(int i,MatchMotion.HeroState actor,int foe,float amount)
        {
            if(bearings!=null)FaceContact(i,motion.HeroAt(foe).Position,target:foe);
            Damage(foe,amount+(Neutrals?.OrangeHeroDamage(i,TickIndex)??0f),actor.Spec.Team,source:i,basic:true);
            Neutrals?.OrangeHit(this,i,foe);
            return true;
        }

        // Use the physical landing point or first visible contact, including
        // a partner's anticipated follow-up at the end of a hook.
        private bool CanReachPartnerTarget(int agent,int target,int slot,KitSkill skill,Vector2 point,float body)
        {
            var owner=motion.HeroAt(agent);
            if(skill.kind=="dash")
            {
                var aim=DashAim(skill,point-owner.Position);
                var landing=KitDashEndpoint(agent,skill,aim,SkillPowerFactor(agent,slot,skill.name_key));
                return Vector2.DistanceSquared(landing,point)<=(skill.radius+body)*(skill.radius+body);
            }
            if(skill.kind!="projectile")return true;
            if(!HasProjectilePath(owner.Position,point,skill,body))return false;
            float contact=MapMotion.SegmentEntry(owner.Position,point,point,body+skill.radius);
            for(int j=0;j<hp.Length;j++)
            {
                if(j==target||!VisibleFoe(owner.Spec.Team,j))continue;
                var blocker=motion.HeroAt(j);
                float entry=MapMotion.SegmentEntry(owner.Position,point,blocker.Position,blocker.Spec.BodyRadius+skill.radius);
                if(entry<contact-.0001f||j<target&&entry<=contact+.0001f)return false;
            }
            return true;
        }

        // A qualifying opening needs a second actor who can already strike.
        // Count neither healing nor an unavailable or geometrically blocked spell.
        internal bool CanFollowNow(int agent,int target)
        {
            if (hp[agent]<=0f||hp[target]<=0f||TickIndex<blockActionUntil[agent]||
                KitCasting(agent,TickIndex)||recall?.Active(agent)==true||KitTaunter(agent,TickIndex)>=0)return false;
            var a=motion.HeroAt(agent);var b=motion.HeroAt(target);
            if(a.Spec.Team==b.Spec.Team||!CanSeeHero(a.Spec.Team,target)||!motion.ClearSight(a.Position,b.Position))return false;
            float range=Vector2.Distance(a.Position,b.Position);
            if(cooldown[agent]<=.00000001&&range<=attacks[agent].Range+b.Spec.BodyRadius)return true;
            if(rosterKits.Length<=agent || rosterKits[agent].Spec is not {} kit)return false;
            for(int slot=0;slot<kit.skills.Length;slot++)
            {
                var s=kit.skills[slot];
                if(!SkillUnlocked(agent,slot+1)||!CanFundSkill(agent,slot+1)||rosterKits[agent].Ready[slot]>TickIndex||s.damage<=0f)continue;
                if(s.kind=="dash" && TickIndex<rosterKits[agent].Rooted)continue;
                float limit=s.kind=="aoe" ? s.radius+(s.place_frac>0f?s.range:0f) : s.range;
                if(range<=limit&&CanReachPartnerTarget(agent,target,slot,s,b.Position,b.Spec.BodyRadius))return true;
            }
            return false;
        }

        // Decide from the visible victim and our own committed casts. Do not
        // reserve targets by ID: misses, interrupted channels and fog release
        // the next control naturally. A real interrupt can supersede a root.
        private bool HoldControl(int i,int foe,KitSkill skill)
        {
            if(!TeamPlay||foe<0||skill.stun_sec<=0f&&skill.root_sec<=0f&&skill.taunt_sec<=0f)return false;
            uint impact=TickIndex+SkillTiming.Ticks(skill.windup_sec);
            var victim=motion.HeroAt(foe);
            if(skill.speed>0f)
                impact+=SkillTiming.Ticks(Math.Max(0f,Vector2.Distance(motion.HeroAt(i).Position,victim.Position)-
                    skill.spawn_offset-victim.Spec.BodyRadius-skill.radius)/skill.speed);
            if(impact<blockActionUntil[foe] || KitTaunter(foe,impact)>=0)return true;
            if(skill.map_hook_pull_sec<=0f && SpellImmune(foe) && impact<plans[foe].Until)return true;
            if(skill.stun_sec>0f && KitCasting(foe,TickIndex))
            {
                foreach(var pending in pendingHooks)
                    if(pending.Owner==foe)return false;
                foreach(var zone in kitZones)
                    if(zone.Owner==foe&&zone.Skill.cast_lock_sec>0f&&zone.Field.EndsBefore>impact)return false;
            }
            if(impact<rosterKits[foe].Rooted)return true;
            int side=motion.HeroAt(i).Spec.Team;
            if(Squad(side) && IncomingControl(side,foe,impact))return true;
            foreach(var zone in kitZones)
            {
                var other=zone.Skill;
                if((other.stun_sec<=0f&&other.root_sec<=0f)||(zone.AlreadyControlled&(1u<<foe))!=0||
                    zone.Field.EndsBefore<=TickIndex || motion.HeroAt(zone.Owner).Spec.Team!=motion.HeroAt(i).Spec.Team ||
                    !zone.Field.Contains(victim.Position))continue;
                uint first=Math.Max(TickIndex,zone.Field.StartsAt);
                uint end=first+SkillTiming.Ticks(Math.Max(other.stun_sec,other.root_sec));
                // Do not give up a guaranteed earlier cast for a later telegraph.
                if(Squad(side) && first>impact)continue;
                if(first<impact+SkillTiming.Ticks(Math.Max(skill.taunt_sec,Math.Max(skill.stun_sec,skill.root_sec))) &&
                    impact<end)return true;
            }
            return false;
        }

        // Evaluate the point at which the chain will deposit the target,
        // not its current, usually much more distant, position.
        private bool HookPartner(int owner,int target,KitSkill hook,Vector2 delta)
        {
            var caster=motion.HeroAt(owner);
            float body=motion.HeroAt(target).Spec.BodyRadius;
            var point=caster.Position+Direction(delta,caster.Facing)*(caster.Spec.BodyRadius+body+.12f);
            float delay=hook.windup_sec+hook.map_hook_pull_sec+delta.Length()/hook.speed;
            uint arrival=TickIndex+SkillTiming.Ticks(delay);
            for(int j=0;j<hp.Length;j++)
            {
                if(j==owner||motion.HeroAt(j).Spec.Team!=caster.Spec.Team||hp[j]<MaxHealth(j)*tactics!.retreat_hp_frac||
                    recovering[j]||retreatUntil[j]>TickIndex||recall?.Active(j)==true||blockActionUntil[j]>arrival||
                    KitCasting(j,arrival)||KitTaunter(j,arrival)>=0)continue;
                var ally=motion.HeroAt(j);
                if(!motion.ClearSight(ally.Position,point))continue;
                float gap=Vector2.Distance(ally.Position,point);
                if(gap<=attacks[j].Range+body&&cooldown[j]<=delay)return true;
                if(rosterKits[j].Spec is not {} kit)continue;
                for(int slot=0;slot<kit.skills.Length;slot++)
                {
                    var s=kit.skills[slot];
                    if(!SkillUnlocked(j,slot+1)||!CanFundSkill(j,slot+1)||s.damage<=0f||rosterKits[j].Ready[slot]>arrival||s.kind=="dash"&&rosterKits[j].Rooted>arrival)continue;
                    float reach=s.kind=="aoe" ? s.radius+(s.place_frac>0f?s.range:0f) : s.range;
                    if(gap<=reach&&CanReachPartnerTarget(j,target,slot,s,point,body))return true;
                }
            }
            return false;
        }

        private bool AwaitingHook(int i,int foe)
        {
            if(!TeamPlay)return false;
            var order=orders[motion.HeroAt(i).Spec.Team];
            if(order.Task!=TeamTask.Focus||order.Foe!=foe||order.Front==i||!order.Includes(i))return false;
            foreach(var p in pendingHooks)if(p.Owner==order.Front)return true;
            foreach(var bolt in kitBolts)if(bolt.Owner==order.Front&&bolt.Skill.map_hook_pull_sec>0f)return true;
            return false;
        }
        private Vector2? PullDestination(int i,int foe)
        {
            if(!TeamPlay)return null;
            var actor=motion.HeroAt(i);
            foreach(var pull in hookPulls)
            {
                if(pull.Target!=foe||pull.End<=TickIndex||hp[pull.Owner]<=0f)continue;
                var source=motion.HeroAt(pull.Owner);
                if(source.Spec.Team!=actor.Spec.Team||!CanSeeHero(actor.Spec.Team,foe))continue;
                var victim=motion.HeroAt(foe);
                var delta=victim.Position-source.Position;
                if(delta.LengthSquared()<.0001f || !motion.ClearSight(source.Position,victim.Position))continue;
                return source.Position+Vector2.Normalize(delta)*(source.Spec.BodyRadius+victim.Spec.BodyRadius+.12f);
            }
            return null;
        }
    }
}

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal enum TeamTrial { None, Wave, Ward, Buff, Split }
        private TeamTrial teamTrial;
        internal TacticsRules TrialRules=>tactics!;
        internal bool EnabledTrial(TeamTrial trial)=>teamTrial==trial;
        internal void EnableTeamTrial(TeamTrial trial)
        {
            if(!BotScrimmage||!TeamPlay||TickIndex!=0||IsRecordingReplay||authorityInputs!=null||teamTrial!=TeamTrial.None||
               trial==TeamTrial.None||chasing.Length!=0)throw new InvalidOperationException("Fresh unrecorded scrimmage required.");
            teamTrial=trial;
            if(trial==TeamTrial.Buff)Neutrals!.EnableTransfers(this);
        }
    }
}
